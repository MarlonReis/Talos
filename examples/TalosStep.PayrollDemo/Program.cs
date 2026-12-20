using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Xml.Linq;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var registration = args.Contains("--registration", StringComparer.Ordinal);
        var controls = args.Contains("--controls", StringComparer.Ordinal);
        var splash = args.Contains("--splash", StringComparer.Ordinal);
        var main = registration ? RegistrationWindow() : controls ? ControlsWindow() : ValidatorWindow();
        main.Closed += (_, _) => application.Shutdown();

        if (!splash)
        {
            application.Run(main);
            return;
        }

        var starting = new Window
        {
            Title = "Starting",
            Width = 260,
            Height = 100,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Content = new TextBlock { Text = "Starting", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        starting.Loaded += (_, _) =>
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(750) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                application.MainWindow = main;
                main.Show();
                starting.Close();
            };
            timer.Start();
        };
        application.Run(starting);
    }

    private static Window ValidatorWindow()
    {
        var path = new TextBox { MinWidth = 340 };
        Id(path, "XmlPath");
        var status = new TextBlock();
        var message = new TextBlock();
        var clicks = new TextBlock { Text = "Clicks: 0" };
        var clickCount = 0;
        var validate = new Button { Content = "Validate", Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        Id(validate, "Validate");
        validate.Click += (_, _) =>
        {
            clickCount++;
            clicks.Text = $"Clicks: {clickCount}";
            if (!File.Exists(path.Text))
            {
                status.Text = "Rejected";
                message.Text = "File not found";
                return;
            }

            try
            {
                var document = XDocument.Load(path.Text);
                var root = document.Root;
                var valid = root is not null && root.Name.LocalName == "Demo" &&
                    !string.IsNullOrWhiteSpace((string?)root.Attribute("id"));
                status.Text = valid ? "Accepted" : "Rejected";
                message.Text = valid ? "XML validated" : "Invalid XML";
            }
            catch (System.Xml.XmlException)
            {
                status.Text = "Rejected";
                message.Text = "Invalid XML";
            }
        };

        var content = new StackPanel { Margin = new Thickness(20) };
        content.Children.Add(new TextBlock { Text = "XML file" });
        content.Children.Add(path);
        content.Children.Add(validate);
        content.Children.Add(status);
        content.Children.Add(message);
        content.Children.Add(clicks);
        var window = CreateWindow("XML Validator", content);
        Id(window, "MainWindow");
        return window;
    }

    private static Window RegistrationWindow()
    {
        var addressSaves = 0;
        var contactSaves = 0;
        var addressCount = new TextBlock { Text = "Address saves: 0" };
        var contactCount = new TextBlock { Text = "Contact saves: 0" };
        var addressStatus = new TextBlock();
        var contactStatus = new TextBlock();
        var content = new StackPanel { Margin = new Thickness(20) };
        var localized = new Button { Content = "Validação", HorizontalAlignment = HorizontalAlignment.Left };
        Id(localized, "Localized");
        content.Children.Add(localized);
        content.Children.Add(Panel("Address", addressCount, addressStatus, owner =>
        {
            if (Confirm(owner))
            {
                addressSaves++;
                addressCount.Text = $"Address saves: {addressSaves}";
                addressStatus.Text = "Address saved";
            }
        }));
        content.Children.Add(Panel("Contact", contactCount, contactStatus, owner =>
        {
            if (Confirm(owner))
            {
                contactSaves++;
                contactCount.Text = $"Contact saves: {contactSaves}";
                contactStatus.Text = "Contact saved";
            }
        }));
        return CreateWindow("Registration", content);
    }

    private static GroupBox Panel(string name, TextBlock count, TextBlock status, Action<Window> save)
    {
        var body = new StackPanel();
        var button = new Button { Content = "Save", HorizontalAlignment = HorizontalAlignment.Left };
        button.Click += (_, _) => button.Dispatcher.BeginInvoke(DispatcherPriority.Background,
            new Action(() => save(Window.GetWindow(button) ?? throw new InvalidOperationException("The save button has no window."))));
        body.Children.Add(button);
        body.Children.Add(count);
        body.Children.Add(status);
        var panel = new GroupBox { Header = name, Margin = new Thickness(0, 8, 0, 0), Content = body };
        Id(panel, name);
        return panel;
    }

    private static bool Confirm(Window owner)
    {
        var yes = new Button { Content = "Yes", MinWidth = 80, HorizontalAlignment = HorizontalAlignment.Center };
        var dialog = new Window
        {
            Title = "Confirmation",
            Owner = owner,
            Width = 240,
            Height = 120,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = yes
        };
        yes.Click += (_, _) => dialog.DialogResult = true;
        return dialog.ShowDialog() == true;
    }

    private static Window ControlsWindow()
    {
        var state = new TextBlock { Text = "Idle" };
        Id(state, "State");
        var name = new TextBox { Text = "initial" };
        Id(name, "Name");
        var locked = new TextBox { Text = "fixed", IsReadOnly = true };
        Id(locked, "Locked");

        var countries = new ListBox { MinWidth = 160, Height = 60 };
        Id(countries, "Countries");
        foreach (var country in new[] { "Brazil", "Chile", "Peru" }) countries.Items.Add(country);
        countries.SelectionChanged += (_, _) =>
        {
            if (countries.SelectedItem is string selected) state.Text = "Selected " + selected;
        };

        var agree = new CheckBox { Content = "Agree" };
        Id(agree, "Agree");
        agree.Checked += (_, _) => state.Text = "Agree on";
        agree.Unchecked += (_, _) => state.Text = "Agree off";
        var maybe = new CheckBox { Content = "Maybe", IsThreeState = true, IsChecked = null };
        Id(maybe, "Maybe");

        var disabled = new Button { Content = "Disabled", IsEnabled = false };
        Id(disabled, "Disabled");
        var plain = new TextBlock { Text = "Plain" };
        Id(plain, "Plain");
        var localized = new Button { Content = "Validação" };
        Id(localized, "Localized");

        var menu = new Menu();
        Id(menu, "Menu");
        menu.Items.Add(new MenuItem { Header = "File" });

        var addressCount = new TextBlock { Text = "Address saves: 0" };
        var contactCount = new TextBlock { Text = "Contact saves: 0" };
        var addressStatus = new TextBlock();
        var contactStatus = new TextBlock();
        var saveCounts = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["Address"] = 0,
            ["Contact"] = 0
        };
        var saveStatus = new Dictionary<string, TextBlock>(StringComparer.Ordinal)
        {
            ["Address"] = addressStatus,
            ["Contact"] = contactStatus
        };
        var counters = new Dictionary<string, TextBlock>(StringComparer.Ordinal)
        {
            ["Address"] = addressCount,
            ["Contact"] = contactCount
        };
        var panels = new StackPanel();
        panels.Children.Add(Panel("Address", addressCount, addressStatus, owner => Save("Address", owner)));
        panels.Children.Add(Panel("Contact", contactCount, contactStatus, owner => Save("Contact", owner)));

        var notice = new Button { Content = "Open notice" };
        Id(notice, "Notice");

        var items = new StackPanel();
        foreach (var index in Enumerable.Range(1, 20))
            items.Children.Add(new TextBlock { Text = $"Row {index}", Margin = new Thickness(2) });
        var scroll = new ScrollViewer
        {
            Height = 100,
            Width = 240,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = items
        };
        Id(scroll, "Scroller");

        var body = new StackPanel { Margin = new Thickness(16) };
        body.Children.Add(state);
        body.Children.Add(name);
        body.Children.Add(locked);
        body.Children.Add(countries);
        body.Children.Add(agree);
        body.Children.Add(maybe);
        body.Children.Add(disabled);
        body.Children.Add(plain);
        body.Children.Add(localized);
        body.Children.Add(menu);
        body.Children.Add(notice);
        body.Children.Add(scroll);
        body.Children.Add(panels);
        var window = CreateWindow("Controls", new ScrollViewer { Content = body });
        window.Height = 720;
        notice.Click += (_, _) => notice.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(ShowNotice));

        void Save(string panel, Window owner)
        {
            if (!Confirm(owner)) return;
            saveCounts[panel]++;
            counters[panel].Text = $"{panel} saves: {saveCounts[panel]}";
            saveStatus[panel].Text = $"{panel} saved";
            state.Text = $"{panel} saved";
        }

        void ShowNotice()
        {
            var dismiss = new Button { Content = "Dismiss", HorizontalAlignment = HorizontalAlignment.Center };
            var dialog = new Window
            {
                Title = "Notice",
                Owner = window,
                Width = 240,
                Height = 120,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = dismiss
            };
            dismiss.Click += (_, _) => dialog.Close();
            dialog.ShowDialog();
        }

        return window;
    }

    private static Window CreateWindow(string title, UIElement content) => new()
    {
        Title = title,
        Width = 440,
        Height = 440,
        WindowStartupLocation = WindowStartupLocation.CenterScreen,
        Content = content
    };

    private static void Id(DependencyObject element, string id) => AutomationProperties.SetAutomationId(element, id);
}
