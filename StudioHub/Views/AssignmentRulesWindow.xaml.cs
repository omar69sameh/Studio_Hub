using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace StudioHub;

public partial class AssignmentRulesWindow : Window
{
    internal sealed record ScopeChoice(ConceptStatus Value, string Label);
    private sealed record RouteChoice(ProductionRoute Value, string Label);

    internal static ScopeChoice[] ScopeChoices { get; } =
    [
        new(ConceptStatus.Unspecified, "Any / unconfirmed"),
        new(ConceptStatus.DirectionRequired, "New direction needed"),
        new(ConceptStatus.ApprovedDirection, "Approved direction ready"),
        new(ConceptStatus.Conflicting, "Conflicting directions")
    ];

    private sealed class RuleRow(AssignmentRule rule, DemoPerson[] creatives) : INotifyPropertyChanged
    {
        private ProductionRoute route = rule.Route;
        public bool Enabled { get; set; } = rule.Enabled;
        public string Agency { get; set; } = rule.Agency;
        public bool FreelanceOnly { get; set; } = rule.FreelanceOnly;
        public ConceptStatus Scope { get; set; } = rule.Scope;
        public string PreferredCreativeId { get; set; } = rule.PreferredCreativeId ?? "";
        public RouteChoice[] Routes { get; } =
            [new(ProductionRoute.DirectToDesigner, "Direct to Designer"), new(ProductionRoute.CreativeFirst, "Creative First")];
        public ScopeChoice[] Scopes { get; } = ScopeChoices[..3];
        public DemoPerson[] Creatives { get; } = creatives;
        public bool IsCreativeRoute => Route == ProductionRoute.CreativeFirst;
        public ProductionRoute Route
        {
            get => route;
            set
            {
                route = value;
                PropertyChanged?.Invoke(this, new(nameof(IsCreativeRoute)));
            }
        }
        public event PropertyChangedEventHandler? PropertyChanged;

        internal AssignmentRule ToRule() =>
            new(rule.Id, Agency ?? "", FreelanceOnly, Scope, Route,
                IsCreativeRoute && !string.IsNullOrEmpty(PreferredCreativeId) ? PreferredCreativeId : null, Enabled);
    }

    private readonly ObservableCollection<RuleRow> rows;
    private readonly DemoPerson[] creatives;
    private readonly DemoStore store;
    private readonly DemoAccount actor;

    internal AssignmentRulesWindow(DemoStore store, DemoAccount actor)
    {
        this.store = store;
        this.actor = actor;
        InitializeComponent();
        var recorded = store.AdviserRules.Select(item => item.PreferredCreativeId).OfType<string>();
        var ids = store.Team.Where(person => person.Roles.HasFlag(TeamRole.Creative)).Select(person => person.Id).Concat(recorded).Distinct();
        creatives = [new("", "No preference"), .. ids.Select(id => new DemoPerson(id, store.PersonName(id)))];
        rows = new(store.AdviserRules.Select(item => new RuleRow(item, creatives)));
        RulesGrid.ItemsSource = rows;
    }

    private void AddRule(object sender, RoutedEventArgs e)
    {
        var row = new RuleRow(new(Guid.NewGuid(), "", false, ConceptStatus.Unspecified, ProductionRoute.DirectToDesigner, null, true), creatives);
        rows.Add(row);
        RulesGrid.SelectedItem = row;
        RulesGrid.ScrollIntoView(row);
    }

    private void SaveRules(object sender, RoutedEventArgs e)
    {
        RulesGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        RulesGrid.CommitEdit(DataGridEditingUnit.Row, true);
        try
        {
            store.SaveAdviserRules(rows.Select(row => row.ToRule()), actor);
            DialogResult = true;
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
        {
            RulesStatus.Text = error.Message;
        }
    }
}
