using static StudioHub.WorkspaceDialogs;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;

namespace StudioHub;

public partial class MainWindow
{
    private sealed record ContractChoice(Guid? Id, string Label)
    {
        public override string ToString() => Label;
    }

    private ContractChoice[] ContractChoices(string agency, Guid? current = null) => store.Contracts
        .Where(contract => contract.Id == current || (!contract.Archived &&
            contract.Agency.Equals(agency.Trim(), StringComparison.OrdinalIgnoreCase)))
        .OrderBy(contract => contract.Name, StringComparer.CurrentCultureIgnoreCase)
        .Select(contract => new ContractChoice(contract.Id, contract.Archived ? $"{contract.Name} (archived)" : contract.Name))
        .Prepend(new ContractChoice(null, "No contract")).ToArray();

    private sealed record IntakeClientChoice(string Agency, bool IsOther = false)
    {
        public override string ToString() => IsOther ? "Other…" : Agency;
    }

    private void RefreshIntakeClients()
    {
        var current = ClientName.SelectedItem as IntakeClientChoice;
        IntakeClientChoice[] choices = [.. store.AgencyChoices().Select(agency => new IntakeClientChoice(agency)), new("", IsOther: true)];
        ClientName.ItemsSource = choices;
        ClientName.SelectedItem = current is null ? null : choices.FirstOrDefault(choice =>
            choice.IsOther == current.IsOther && choice.Agency.Equals(current.Agency, StringComparison.OrdinalIgnoreCase));
    }

    private void UpdateIntakeClientFields()
    {
        var client = ClientName.SelectedItem as IntakeClientChoice;
        bool freelance = client?.IsOther == true;
        IntakeOtherClientFields.Visibility = VisibleWhen(freelance);
        IntakeProjectType.Visibility = VisibleWhen(client is not null);
        IntakeProjectType.Text = freelance ? "Freelance project" : "Studio project";
    }

    private void OpenAgencies(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        var window = DialogWindow(this, "Agencies", 540, 500);
        var layout = new DockPanel { Margin = new Thickness(22) };
        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(header, Dock.Top);
        layout.Children.Add(header);
        header.Children.Add(new TextBlock { Text = "Agencies", Style = (Style)FindResource("SectionTitle") });
        var add = WorkspaceButton("Add agency");
        add.Style = (Style)FindResource("Primary");
        var delete = WorkspaceButton("Delete agency");
        delete.SetResourceReference(BackgroundProperty, "LinkPeach");
        delete.IsEnabled = false;
        header.Children.Add(new WrapPanel { Children = { add, delete } });
        var list = new ListBox { ItemsSource = store.AgencyChoices() };
        list.SelectionChanged += (_, _) => delete.IsEnabled = list.SelectedItem is string;
        delete.Click += (_, _) => TryAction(() =>
        {
            if (list.SelectedItem is string agency && MessageBox.Show(window,
                $"Delete {agency} from the agency list? Existing projects and reports will keep this name.",
                "Delete agency", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
            {
                store.DeleteAgency(account, agency);
                list.ItemsSource = store.AgencyChoices();
            }
            return "";
        });
        layout.Children.Add(new Border { Style = (Style)FindResource("Card"), Padding = new Thickness(12), Child = list });
        window.Content = layout;
        add.Click += (_, _) =>
        {
            WorkspaceForm(window, "Add agency", panel =>
            {
                var name = FormText(panel, "Agency name");
                name.MaxLength = 120;
                AutomationProperties.SetAutomationId(name, "AgencyName");
                return () => store.AddAgency(account, name.Text);
            });
            list.ItemsSource = store.AgencyChoices();
        };
        window.ShowDialog();
        RefreshIntakeClients();
        return "";
    });

    private sealed record ProjectContractChoice(string Id, string Label);

    private void AssignProjectContracts(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        var active = store.Contracts.Where(contract => !contract.Archived).OrderBy(contract => contract.Name).ToArray();
        if (active.Length == 0)
            throw new ArgumentException("Add an active contract in Contracts first.");
        var agencies = active.Select(contract => contract.Agency).Distinct(StringComparer.OrdinalIgnoreCase).Order().ToArray();
        var window = DialogWindow(this, "Assign contracts", 760, 620);
        var layout = new DockPanel { Margin = new Thickness(22) };
        window.Content = layout;
        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(header, Dock.Top);
        layout.Children.Add(header);
        header.Children.Add(new TextBlock { Text = "Assign projects to a contract", Style = (Style)FindResource("SectionTitle") });
        var agency = FormSelect(header, "Agency / client", agencies);
        var contract = FormSelect(header, "Contract", Array.Empty<AgencyContract>());
        contract.DisplayMemberPath = nameof(AgencyContract.Name);

        var footer = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);
        var feedback = new TextBlock { TextWrapping = TextWrapping.Wrap };
        footer.Children.Add(feedback);
        var save = WorkspaceButton("Assign selected projects");
        save.Style = (Style)FindResource("Primary");
        footer.Children.Add(save);

        var list = new ListBox
        {
            SelectionMode = SelectionMode.Multiple,
            DisplayMemberPath = nameof(ProjectContractChoice.Label)
        };
        AutomationProperties.SetName(list, "Projects to assign");
        layout.Children.Add(list);
        var names = store.Contracts.ToDictionary(item => item.Id, item => item.Name);
        void UpdateSelection()
        {
            int count = list.SelectedItems.Count;
            save.IsEnabled = count > 0 && contract.SelectedItem is AgencyContract;
            feedback.Text = count == 0
                ? list.Items.Count == 0 ? "No projects for this agency." : "Click each project you want to assign."
                : $"{count} selected. Assigning replaces any existing contract on these projects.";
        }

        void LoadAgency()
        {
            string selectedAgency = (string)agency.SelectedItem;
            contract.ItemsSource = active.Where(item => item.Agency.Equals(selectedAgency, StringComparison.OrdinalIgnoreCase)).ToArray();
            contract.SelectedIndex = 0;
            list.ItemsSource = store.Projects.Where(project => project.Client.Trim().Equals(selectedAgency, StringComparison.OrdinalIgnoreCase))
                .OrderBy(project => project.ContractId.HasValue).ThenByDescending(project => project.Received)
                .Select(project => new ProjectContractChoice(project.Id,
                    $"{project.Id}  ·  {project.Title}  ·  {project.ReceivedLabel}  ·  {(project.ContractId is Guid id ? names.GetValueOrDefault(id, "Contract unavailable") : "No contract")}"))
                .ToArray();
            UpdateSelection();
        }

        var current = ProjectsGrid.SelectedItem as Project;
        agency.SelectedItem = agencies.FirstOrDefault(item => item.Equals(current?.Client.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? agencies[0];
        agency.SelectionChanged += (_, _) => LoadAgency();
        contract.SelectionChanged += (_, _) => UpdateSelection();
        list.SelectionChanged += (_, _) => UpdateSelection();
        LoadAgency();
        int assignedCount = 0;
        save.Click += (_, _) =>
        {
            if (contract.SelectedItem is not AgencyContract target) return;
            var ids = list.SelectedItems.Cast<ProjectContractChoice>().Select(item => item.Id).ToArray();
            try
            {
                store.SetProjectContracts(account, ids, target.Id);
                assignedCount = ids.Length;
                window.DialogResult = true;
            }
            catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
            {
                feedback.Text = error.Message;
            }
        };
        if (window.ShowDialog() != true) return "";
        RefreshAssignmentProjects(current?.Id);
        return assignedCount == 1 ? "1 project assigned to the contract." : $"{assignedCount} projects assigned to the contract.";
    });

    private void LinkProjectContract(object sender, RoutedEventArgs e) => TryAction(() =>
    {
        if (ProjectsGrid.SelectedItem is not Project project)
            throw new ArgumentException("Select a project.");
        WorkspaceForm(this, "Project contract", panel =>
        {
            var choice = FormSelect(panel, project.ClientLabel, ContractChoices(project.Client, project.ContractId));
            choice.SelectedItem = choice.Items.Cast<ContractChoice>().FirstOrDefault(item => item.Id == project.ContractId)
                ?? choice.Items[0];
            return () => store.SetProjectContract(account, project.Id, ((ContractChoice)choice.SelectedItem).Id);
        });
        RefreshAssignmentProjects(project.Id);
        return "";
    });

    private void OpenLegacyContracts(Window owner) => TryAction(() =>
    {
        var window = DialogWindow(owner, "Contracts", 780, 520);
        var layout = new DockPanel { Margin = new Thickness(22) };
        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(header, Dock.Top);
        layout.Children.Add(header);
        header.Children.Add(new TextBlock { Text = "Contracts", Style = (Style)FindResource("SectionTitle") });
        var actions = new WrapPanel();
        header.Children.Add(actions);
        var feedback = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        header.Children.Add(feedback);
        var grid = new DataGrid();
        layout.Children.Add(grid);
        window.Content = layout;

        void Column(string title, string path, double weight) => grid.Columns.Add(new DataGridTextColumn
        {
            Header = title, Binding = new Binding(path), Width = new DataGridLength(weight, DataGridLengthUnitType.Star),
            ElementStyle = (Style)FindResource("TableText")
        });
        Column("Agency", "Contract.Agency", 2);
        Column("Contract", "Contract.Name", 2);
        Column("Status", "Status", 1);
        Column("Linked projects", "ProjectCount", 1);
        void Refresh()
        {
            var counts = store.Projects.Where(project => project.ContractId.HasValue)
                .ToLookup(project => project.ContractId);
            grid.ItemsSource = store.Contracts.OrderBy(contract => contract.Archived)
                .ThenBy(contract => contract.Agency).ThenBy(contract => contract.Name)
                .Select(contract => new ContractListRow(contract, counts[contract.Id].Count())).ToArray();
            feedback.Text = store.Contracts.Count == 0 ? "Add your first agency contract." : "";
        }

        void Edit(AgencyContract? contract) => WorkspaceForm(window, contract is null ? "Add contract" : "Edit contract", panel =>
        {
            var agency = FormText(panel, "Agency / client", contract?.Agency ?? (ClientName.SelectedItem as IntakeClientChoice)?.Agency ?? IntakeOtherClientName.Text);
            var name = FormText(panel, "Contract name or reference", contract?.Name ?? "");
            AutomationProperties.SetAutomationId(agency, "ContractAgency");
            AutomationProperties.SetAutomationId(name, "ContractName");
            return () => store.SaveContract(account, contract?.Id, agency.Text, name.Text, contract?.Archived ?? false);
        });

        void ActionButton(string label, Action callback, bool needsSelection = false)
        {
            var button = WorkspaceButton(label);
            actions.Children.Add(button);
            if (needsSelection)
            {
                button.IsEnabled = false;
                grid.SelectionChanged += (_, _) => button.IsEnabled = grid.SelectedItem is ContractListRow;
            }
            button.Click += (_, _) =>
            {
                try { callback(); Refresh(); }
                catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
                { feedback.Text = error.Message; }
            };
        }

        ActionButton("Add contract", () => Edit(null));
        ActionButton("Edit", () => Edit(((ContractListRow)grid.SelectedItem).Contract), true);
        ActionButton("Delete or archive…", () =>
        {
            var row = (ContractListRow)grid.SelectedItem;
            string message = row.ProjectCount == 0 ? $"Delete {row.Contract.Label}?"
                : $"Archive {row.Contract.Label}? Linked projects and monthly history will be kept.";
            if (MessageBox.Show(window, message, "Remove contract", MessageBoxButton.YesNo,
                MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                store.DeleteContract(account, row.Contract.Id);
        }, true);
        ActionButton("Restore", () =>
        {
            var contract = ((ContractListRow)grid.SelectedItem).Contract;
            store.SaveContract(account, contract.Id, contract.Agency, contract.Name);
        }, true);
        Refresh();
        window.ShowDialog();
        RefreshIntakeClients();
        LoadOverview(ProjectsGrid.SelectedItem as Project);
        UpdateLegacyContractButtons();
        return "";
    });

    private void UpdateLegacyContractButtons()
    {
        BulkContractsButton.Visibility = VisibleWhen(store.Contracts.Any(contract => !contract.Archived));
        ProjectContractButton.Visibility = VisibleWhen(ProjectsGrid.SelectedItem is Project project &&
            (project.ContractId.HasValue || store.Contracts.Any(contract => !contract.Archived &&
                contract.Agency.Equals(project.Client.Trim(), StringComparison.OrdinalIgnoreCase))));
    }

    private sealed record ContractListRow(AgencyContract Contract, int ProjectCount)
    {
        public string Status => Contract.Archived ? "Archived" : "Active";
    }
}
