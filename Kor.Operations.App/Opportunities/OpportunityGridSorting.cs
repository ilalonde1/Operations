using System.ComponentModel;
using System.Windows.Controls;

namespace Kor.Operations.App.Opportunities;

internal static class OpportunityGridSorting
{
    // WPF normally starts ascending. Money starts with the largest known estimate;
    // the display text (including ranges and regional budgets) never controls the order.
    internal static void SortValueFirst(object sender, DataGridSortingEventArgs e)
    {
        if (e.Column.SortMemberPath != "Model.EstimatedValue") return;
        e.Handled = true;
        var grid = (DataGrid)sender;
        var direction = e.Column.SortDirection == ListSortDirection.Descending
            ? ListSortDirection.Ascending : ListSortDirection.Descending;
        foreach (var column in grid.Columns) column.SortDirection = null;
        using (grid.Items.DeferRefresh())
        {
            grid.Items.SortDescriptions.Clear();
            grid.Items.SortDescriptions.Add(new SortDescription("Model.EstimatedValue", direction));
            grid.Items.SortDescriptions.Add(new SortDescription("Id", ListSortDirection.Ascending));
        }
        e.Column.SortDirection = direction;
    }
}
