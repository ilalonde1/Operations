#nullable enable
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Data;

namespace Kor.Operations.Financials
{
    public partial class FinancialMetricDictionaryWindow : Window
    {
        private readonly List<FinancialMetricDefinition> _allDefinitions;
        private readonly ICollectionView _view;
        private string _categoryFilter = "All";

        public FinancialMetricDictionaryWindow()
        {
            InitializeComponent();

            _allDefinitions = FinancialMetricDefinitions.Definitions.Values
                .OrderBy(d => d.DisplayName, System.StringComparer.OrdinalIgnoreCase)
                .ToList();

            MetricsList.ItemsSource = _allDefinitions;
            _view = CollectionViewSource.GetDefaultView(MetricsList.ItemsSource);
            _view.Filter = FilterMetric;

            // D95 (Codex 20 Dec): the category buttons come from the entries themselves.
            foreach (var cat in CategoryChoices(_allDefinitions))
            {
                var button = new System.Windows.Controls.Button
                {
                    Content = cat,
                    Tag = cat,
                    Margin = new Thickness(0, 0, 8, 6),
                    Style = (Style)FindResource("Button.Secondary"),
                };
                System.Windows.Automation.AutomationProperties.SetName(button, "Category " + cat);
                button.Click += (_, _) => SetCategoryFilter(cat);
                CategoryButtons.Children.Add(button);
            }
            SetCategoryFilter("All");
        }

        /// <summary>D95: "All" then every category the entries carry, in name order.</summary>
        internal static IReadOnlyList<string> CategoryChoices(IEnumerable<FinancialMetricDefinition> definitions)
            => new[] { "All" }
                .Concat(definitions.Select(d => d.Category)
                    .Where(c => !string.IsNullOrWhiteSpace(c))
                    .Distinct(System.StringComparer.OrdinalIgnoreCase)
                    .OrderBy(c => c, System.StringComparer.OrdinalIgnoreCase))
                .ToList();

        private void SearchBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            _view.Refresh();
            UpdateCount();
        }

        private void SetCategoryFilter(string cat)
        {
            _categoryFilter = cat;
            foreach (var button in CategoryButtons.Children.OfType<System.Windows.Controls.Button>())
            {
                var on = string.Equals(button.Tag as string, cat, System.StringComparison.OrdinalIgnoreCase);
                button.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
                button.Background = on ? System.Windows.Media.Brushes.White : System.Windows.Media.Brushes.Transparent;
            }
            _view.Refresh();
            UpdateCount();
        }

        private bool FilterMetric(object item)
        {
            if (item is not FinancialMetricDefinition def)
                return false;

            if (_categoryFilter != "All" && !string.Equals(def.Category, _categoryFilter, System.StringComparison.OrdinalIgnoreCase))
                return false;

            var q = (SearchBox.Text ?? string.Empty).Trim();
            if (q.Length == 0)
                return true;

            return Contains(def.DisplayName, q)
                || Contains(def.Key, q)
                || Contains(def.Description, q)
                || Contains(def.Formula, q);
        }

        private static bool Contains(string? source, string needle)
            => !string.IsNullOrWhiteSpace(source)
               && source.IndexOf(needle, System.StringComparison.OrdinalIgnoreCase) >= 0;

        private void UpdateCount()
        {
            var visible = _view.Cast<object>().Count();
            ResultsCountText.Text = $"{visible:N0} metrics";
        }
    }
}
