#nullable enable
using System;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.App.Options;
using Serilog;

namespace Kor.Operations.Services;

/// <summary>
/// D46 (Codex 20 Dec): a read that could not be completed (HTTP error, bad JSON, network) throws this, so a caller
/// can show "unavailable" and keep its last good data. It used to come back as an empty list, which every screen
/// published as "0 cases", "no open AR" or "nothing in collections".
/// </summary>
internal sealed class CollectionsUnavailableException : Exception
{
    internal CollectionsUnavailableException(string message, Exception? inner = null) : base(message, inner) { }
}

internal sealed class CollectionsClient
{
    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private readonly HttpClient _http;
    private readonly McpServerOptions _mcp;
    private readonly string _authHeader;

    internal CollectionsClient(McpServerOptions mcp) : this(mcp, SharedHttp) { }

    /// <summary>For tests: the same client over a given HttpClient (a fake handler).</summary>
    internal CollectionsClient(McpServerOptions mcp, HttpClient http)
    {
        _http = http;
        _mcp = mcp;
        _authHeader = _mcp.IsConfigured
            ? "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{_mcp.Username}:{_mcp.Password}"))
            : "";
    }

    internal bool IsConfigured => _mcp.IsConfigured;

    internal async Task<IReadOnlyList<CollectionsCaseDto>> GetAllAsync(CancellationToken ct)
        => await GetAsync<IReadOnlyList<CollectionsCaseDto>>("/collections", ct).ConfigureAwait(false)
           ?? Array.Empty<CollectionsCaseDto>();

    internal async Task<IReadOnlyList<CollectionsCaseDto>> GetActiveAsync(CancellationToken ct)
        => await GetAsync<IReadOnlyList<CollectionsCaseDto>>("/collections/active", ct).ConfigureAwait(false)
           ?? Array.Empty<CollectionsCaseDto>();

    // Flat list of (WBS1, Invoice) pairs on every non-Resolved case. Used by
    // the Financials KPI layer to segregate Outstanding into "regular" vs
    // "in collections" without per-case lookups.
    internal async Task<IReadOnlyList<ActiveCaseInvoiceDto>> GetActiveCaseInvoicesAsync(CancellationToken ct)
    {
        var rows = await GetAsync<IReadOnlyList<ActiveCaseInvoiceDto>>("/collections/active-invoices", ct).ConfigureAwait(false)
                   ?? Array.Empty<ActiveCaseInvoiceDto>();
        // R2 (second review 21 Dec): a row with no job or invoice number would match nothing and read as "none in collections".
        return rows.Any(r => string.IsNullOrWhiteSpace(r?.wbS1) || string.IsNullOrWhiteSpace(r?.invoiceNumber)) ? throw Incomplete() : rows;
    }

    private static CollectionsUnavailableException Incomplete()
        => new("Collections could not be read (the server's answer was incomplete).");

    /// <summary>Null only when the server says the case does not exist (404); a failed read throws.</summary>
    internal async Task<CollectionsCaseDetailDto?> GetDetailAsync(long id, CancellationToken ct)
    {
        var detail = await GetAsync<CollectionsCaseDetailDto>($"/collections/{id}", ct, notFoundIsNull: true).ConfigureAwait(false);
        if (detail is null) return null;
        // R2: saving sends the case's whole invoice list, so a case whose list did not arrive complete is not opened.
        return detail.header is null || detail.invoices is null || detail.invoices.Count != detail.header.invoiceCount
               || detail.invoices.Any(i => string.IsNullOrWhiteSpace(i?.wbS1) || string.IsNullOrWhiteSpace(i?.invoiceNumber))
            ? throw Incomplete()
            : detail;
    }

    internal async Task<IReadOnlyList<ClientArInvoiceDto>> GetArByClientAsync(string clientId, CancellationToken ct)
        => await GetAsync<IReadOnlyList<ClientArInvoiceDto>>($"/collections/ar-by-client/{Uri.EscapeDataString(clientId)}", ct).ConfigureAwait(false)
           ?? Array.Empty<ClientArInvoiceDto>();

    internal async Task<long> OpenCaseAsync(OpenCollectionsCaseRequestDto req, CancellationToken ct)
    {
        if (!_mcp.IsConfigured)
        {
            throw new InvalidOperationException("MCP server is not configured.");
        }

        var url = _mcp.ServiceUrl.TrimEnd('/') + "/collections";
        using var request = BuildRequest(HttpMethod.Post, url);
        request.Content = new StringContent(JsonSerializer.Serialize(req), Encoding.UTF8, "application/json");
        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"MCP POST /collections returned HTTP {(int)response.StatusCode}: {body}");
        }

        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("id").GetInt64();
    }

    internal async Task UpdateCaseAsync(long id, UpdateCollectionsCaseRequestDto req, CancellationToken ct)
    {
        if (!_mcp.IsConfigured)
        {
            throw new InvalidOperationException("MCP server is not configured.");
        }

        var url = _mcp.ServiceUrl.TrimEnd('/') + $"/collections/{id}";
        using var request = BuildRequest(HttpMethod.Put, url);
        request.Content = new StringContent(JsonSerializer.Serialize(req), Encoding.UTF8, "application/json");
        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            throw new InvalidOperationException($"MCP PUT /collections/{id} returned HTTP {(int)response.StatusCode}: {body}");
        }
    }

    private async Task<T?> GetAsync<T>(string path, CancellationToken ct, bool notFoundIsNull = false)
    {
        if (!_mcp.IsConfigured)
        {
            throw new CollectionsUnavailableException("The MCP server is not configured, so collections cases cannot be read.");
        }

        var url = _mcp.ServiceUrl.TrimEnd('/') + path;
        string json;
        try
        {
            using var request = BuildRequest(HttpMethod.Get, url);
            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (notFoundIsNull && response.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                return default;
            }

            if (!response.IsSuccessStatusCode)
            {
                Log.Warning("MCP collections GET {Path} returned {Status}: {Body}", path, (int)response.StatusCode, json);
                throw new CollectionsUnavailableException(
                    $"Collections could not be read (the server answered HTTP {(int)response.StatusCode}).");
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (CollectionsUnavailableException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "MCP collections GET {Path} failed.", path);
            throw new CollectionsUnavailableException("Collections could not be read (the server did not answer).", ex);
        }

        try
        {
            return JsonSerializer.Deserialize<T>(json, JsonOptions)
                   ?? throw new CollectionsUnavailableException("Collections could not be read (the server sent nothing).");
        }
        catch (JsonException ex)
        {
            Log.Warning(ex, "MCP collections GET {Path} sent unreadable JSON.", path);
            throw new CollectionsUnavailableException("Collections could not be read (the server's answer was not readable).", ex);
        }
    }

    private HttpRequestMessage BuildRequest(HttpMethod method, string url)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.TryAddWithoutValidation("Authorization", _authHeader);
        var upn = global::Kor.Operations.OperationsApp.SignedInUserUpn;
        if (!string.IsNullOrWhiteSpace(upn))
        {
            request.Headers.TryAddWithoutValidation("X-Kor-User-Upn", upn);
        }

        return request;
    }
}
