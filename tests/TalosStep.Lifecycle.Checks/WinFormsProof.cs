using System.Windows.Forms;

/// <summary>
/// A WinForms window of synthetic controls for the contract tests. It has the same controls, names and automation ids as the WPF window of the
/// example application, so one set of tests can drive both. It holds no real data and has no behavior beyond what the tests observe.
/// </summary>
internal static class WinFormsProof
{
    private static T Named<T>(T control, string id, string? label = null) where T : Control
    {
        control.Name = id;
        if (label != null) control.AccessibleName = label;
        return control;
    }

    public static int Run()
    {
        using var form = Named(new Form { Text = "Controls", ClientSize = new System.Drawing.Size(900, 520), StartPosition = FormStartPosition.CenterScreen }, "MainWindow");
        var state = Named(new Label { Text = "Idle", AutoSize = true, Location = new System.Drawing.Point(12, 12) }, "State");
        var name = Named(new TextBox { Text = "initial", Width = 300, Location = new System.Drawing.Point(12, 40) }, "Name", "Name");
        var locked = Named(new TextBox { Text = "fixed", ReadOnly = true, Width = 300, Location = new System.Drawing.Point(12, 70) }, "Locked", "Locked");
        var countries = Named(new ListBox { Width = 300, Height = 62, Location = new System.Drawing.Point(12, 100) }, "Countries", "Countries");
        countries.Items.AddRange(["Brazil", "Chile", "Peru"]);
        countries.SelectedIndexChanged += (_, _) => state.Text = "Selected " + countries.SelectedItem;
        var agree = Named(new CheckBox { Text = "Agree", AutoSize = true, Location = new System.Drawing.Point(12, 170) }, "Agree", "Agree");
        agree.CheckedChanged += (_, _) => state.Text = agree.Checked ? "Agree on" : "Agree off";
        var maybe = Named(new CheckBox { Text = "Maybe", AutoSize = true, ThreeState = true, CheckState = CheckState.Indeterminate, Location = new System.Drawing.Point(12, 195) }, "Maybe", "Maybe");
        var disabled = Named(new Button { Text = "Disabled", Enabled = false, Location = new System.Drawing.Point(12, 222) }, "Disabled", "Disabled");
        var scroller = Named(new ListBox { Width = 300, Height = 60, Location = new System.Drawing.Point(12, 256) }, "Scroller", "Scroller");
        for (int i = 0; i < 30; i++) scroller.Items.Add("Row " + i);
        var plain = Named(new Label { Text = "plain text", AutoSize = true, Location = new System.Drawing.Point(12, 324) }, "Plain", "Plain");
        var localized = Named(new Button { Text = "Validação", AutoSize = true, Location = new System.Drawing.Point(12, 350) }, "Localized");
        var menu = Named(new MenuStrip { Dock = DockStyle.None, Location = new System.Drawing.Point(12, 384), AutoSize = true }, "Menu", "Menu");
        menu.Items.Add(new ToolStripMenuItem("File"));
        // The notice opens a modal window after the click has returned, so the click itself never waits for it.
        var notice = Named(new Button { Text = "Open notice", AutoSize = true, Location = new System.Drawing.Point(12, 420) }, "Notice");
        notice.Click += (_, _) => form.BeginInvoke(() =>
        {
            using var dialog = Named(new Form { Text = "Notice", ClientSize = new System.Drawing.Size(220, 90), StartPosition = FormStartPosition.CenterParent }, "NoticeDialog");
            // The title bar of a window already has a button named Close, so this one needs another name.
            var close = new Button { Text = "Dismiss", Location = new System.Drawing.Point(20, 20) };
            close.Click += (_, _) => dialog.Close();
            dialog.Controls.Add(close);
            dialog.ShowDialog(form);
        });
        // A click that ends the application while it is being delivered. The caller cannot know whether the click worked.
        var quit = Named(new Button { Text = "Quit", AutoSize = true, Location = new System.Drawing.Point(120, 420) }, "Quit");
        quit.Click += (_, _) => Environment.Exit(0);
        int row = 0;
        foreach (var title in new[] { "Address", "Contact" })
        {
            int saves = 0;
            var group = Named(new GroupBox { Text = title, Width = 340, Height = 100, Location = new System.Drawing.Point(420, 12 + row++ * 112) }, title, title);
            var save = new Button { Text = "Save", Width = 100, Height = 32, Location = new System.Drawing.Point(16, 28) };
            var counter = new Label { Text = title + " saves: 0", AutoSize = true, Location = new System.Drawing.Point(16, 68) };
            save.Click += (_, _) =>
            {
                var yes = new Button { Text = "Yes", Width = 100, Height = 32, Location = new System.Drawing.Point(20, 20) };
                var dialog = Named(new Form { Text = "Confirmation", ClientSize = new System.Drawing.Size(240, 80), Owner = form, StartPosition = FormStartPosition.CenterParent }, "ConfirmationDialog");
                yes.Click += (_, _) =>
                {
                    state.Text = title + " saved";
                    counter.Text = title + " saves: " + ++saves;
                    dialog.Close();
                };
                dialog.Controls.Add(yes);
                dialog.Show();
            };
            group.Controls.Add(save);
            group.Controls.Add(counter);
            form.Controls.Add(group);
        }
        form.Controls.AddRange([state, name, locked, countries, agree, maybe, disabled, scroller, plain, localized, menu, notice, quit]);
        Application.Run(form);
        return 0;
    }
}
