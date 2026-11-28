#nullable enable
using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using Kor.Operations.Services;

namespace Kor.Operations.PMTools.Inspections
{
    /// <summary>
    /// PM Tools → Inspections (Ian, 27 Nov 2026: "build the inspections page and card"). Bookings from the
    /// booking site, days charged from Deltek and reports issued from the monthly reports lists, side by
    /// side by month and by project, with a PDF of the same for the chosen dates.
    /// </summary>
    internal partial class InspectionsWindow : Window
    {
        private readonly InspectionsViewModel _vm;

        public InspectionsWindow(InspectionsViewModel vm)
        {
            _vm = vm ?? throw new ArgumentNullException(nameof(vm));
            InitializeComponent();
            DataContext = _vm;
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            try { await HeaderLoader.ApplyAsync(HeaderBar); }
            catch (Exception ex)
            {
                // Best-effort header decoration; the window is usable without it.
                Serilog.Log.Debug(ex, "InspectionsWindow header decoration failed.");
            }
            if (_vm.Summary is null) await RefreshAsync();
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

        private async System.Threading.Tasks.Task RefreshAsync()
        {
            if (_vm.IsBusy) return;
            RefreshButton.IsEnabled = false;
            try
            {
                await _vm.RefreshAsync();
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "Inspections: refresh failed.");
                MessageBox.Show(this, "The inspection counts could not be read:\n\n" + ex.Message, "Inspections",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                RefreshButton.IsEnabled = true;
            }
        }

        private void ExportPdf_Click(object sender, RoutedEventArgs e)
        {
            if (_vm.Summary is not { } summary) return;
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Save the inspections PDF",
                Filter = "PDF (*.pdf)|*.pdf",
                FileName = InspectionsPdfDocument.DefaultFileName(summary),
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            };
            if (dlg.ShowDialog(this) != true) return;

            var previous = Cursor;
            Cursor = System.Windows.Input.Cursors.Wait;
            try
            {
                if (!InspectionsPdfDocument.TryWritePdf(summary, DateTime.Today, dlg.FileName))
                {
                    MessageBox.Show(this, "The PDF could not be made: Microsoft Edge did not produce it.", "Inspections",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                Process.Start(new ProcessStartInfo(dlg.FileName) { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                Serilog.Log.Warning(ex, "Inspections: PDF export failed for {Path}.", dlg.FileName);
                MessageBox.Show(this, "The PDF could not be saved:\n\n" + ex.Message, "Inspections",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                Cursor = previous;
            }
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
