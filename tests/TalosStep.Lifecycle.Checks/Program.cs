using TalosStep.Lifecycle;
using System.Windows.Forms;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 0 || args[0] == "--bash")
            return RunChecksAsync(args.Length > 1 ? args[1] : null).GetAwaiter().GetResult();
        if (args[0] == "form")
        {
            using var form=new Form { Text="Test controls", Width=400, Height=200 };
            var submit=new Button { Text="Submit", AccessibleName="Submit", Dock=DockStyle.Top };
            var state=new Label { Text="Waiting", Dock=DockStyle.Bottom };
            using var delay=new System.Windows.Forms.Timer { Interval=450 };
            int clicks=0;
            submit.Click+=(_,_)=>{clicks++;delay.Start();};
            delay.Tick+=(_,_)=>
            {
                delay.Stop();
                form.Controls.Remove(state);
                state.Dispose();
                state=new Label { Text=clicks==1 ? "Submitted once" : "Duplicate submission", Dock=DockStyle.Bottom };
                form.Controls.Add(state);
            };
            form.Controls.Add(submit);
            form.Controls.Add(state);
            Application.Run(form);
            return 0;
        }
        if (args[0] == "host")
        {
            // A window with a part that belongs to another process, like an application with a web browser inside.
            using var form = new Form { Name = "Host", Text = "Host", Width = 500, Height = 360 };
            var outer = new Panel { Name = "Outer", Left = 20, Top = 20, Width = 300, Height = 260 };
            var place = new Panel { Name = "Place", Left = 0, Top = 0, Width = 200, Height = 200, BackColor = System.Drawing.Color.White };
            outer.Controls.Add(place);
            outer.Controls.Add(new Button { Name = "Near", Text = "Near", Left = 210, Top = 10 });
            form.Controls.Add(outer);
            form.Controls.Add(new Button { Name = "Far", Text = "Far", Left = 340, Top = 20 });
            form.Shown += (_, _) => System.Diagnostics.Process.Start(Environment.ProcessPath!, ["guest", place.Handle.ToString(System.Globalization.CultureInfo.InvariantCulture), form.Handle.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
            Application.Run(form);
            return 0;
        }
        if (args[0] == "ribbon")
        {
            // A window with a bar whose buttons are slow to describe, and a menu that opens in a window of its own.
            using var form = new Form { Name = "Main", Text = "Main", Width = 500, Height = 300 };
            var state = new Label { Name = "State", Text = "Waiting", Dock = DockStyle.Bottom };
            var open = new Button { Name = "Application", Text = "Application", Dock = DockStyle.Bottom };
            // The click returns at once, and the menu opens after it.
            open.Click += (_, _) => form.BeginInvoke(() =>
            {
                var menu = new Menu { Left = form.Left + 40, Top = form.Top + 60, Width = 160, Height = 80 };
                var item = new Button { Name = "Payroll", Text = "Payroll", Dock = DockStyle.Top };
                item.Click += (_, _) => { state.Text = "Payroll is open"; menu.Close(); };
                menu.Controls.Add(item);
                menu.Show();
            });
            var bar = new ToolStrip { Name = "Bar", Dock = DockStyle.Top };
            for (int number = 0; number < 6; number++) bar.Items.Add(new SlowButton("Item " + number.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            form.Controls.Add(bar);
            form.Controls.Add(open);
            form.Controls.Add(state);
            Application.Run(form);
            return 0;
        }
        if (args[0] == "guest")
        {
            nint place = nint.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture);
            using var seen = new Guest(place) { Name = "Guest", Width = 150, Height = 150, BackColor = System.Drawing.Color.Red };
            seen.Controls.Add(new Button { Name = "Inside", Text = "Inside", Left = 10, Top = 10 });
            seen.Controls.Add(new TextBox { Name = "Far", Text = "typed", Left = 10, Top = 60 });
            using var empty = new Guest(place) { Name = "Empty", Left = 180, Top = 180, Width = 0, Height = 0 };
            using var hidden = new Guest(place) { Name = "Hidden", Left = 160, Width = 30, Height = 150, Visible = false };
            using var direct = new Guest(nint.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture)) { Name = "Direct", Left = 340, Top = 100, Width = 40, Height = 40, BackColor = System.Drawing.Color.Red };
            seen.CreateControl();
            direct.CreateControl();
            empty.CreateControl();
            _ = hidden.Handle;
            Application.Run();
            return 0;
        }
        if (args[0] == "login")
        {
            // The first window closes, and some time later another one opens in the same process.
            using var delay = new System.Windows.Forms.Timer { Interval = 500 };
            var login = new Form { Name = "LoginForm", Text = "Login", Width = 350, Height = 150 };
            var enter = new Button { Name = "Enter", Text = "Enter", Dock = DockStyle.Top };
            enter.Click += (_, _) => { login.Close(); delay.Start(); };
            login.Controls.Add(enter);
            delay.Tick += (_, _) =>
            {
                delay.Stop();
                var main = new Form { Name = "MainForm", Text = "Main", Width = 400, Height = 200 };
                main.Controls.Add(new Label { Name = "Welcome", Text = "Welcome", Dock = DockStyle.Top });
                main.FormClosed += (_, _) => Application.ExitThread();
                main.Show();
            };
            login.Show();
            Application.Run();
            return 0;
        }
        if (args[0] == "controls") return WinFormsProof.Run();
        if (args[0] == "window")
        {
            if(args.Length>2) Thread.Sleep(int.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture));
            using var form = new Form { Text = args[1], Width = 350, Height = 150 };
            using var timer = new System.Windows.Forms.Timer { Interval = 30000 };
            timer.Tick += (_, _) => form.Close();
            timer.Start();
            Application.Run(form);
            return 0;
        }
        if (args[0] == "stubborn")
        {
            // A window that ignores close requests until the process is terminated.
            using var form = new Form { Text = args[1], Width = 350, Height = 150 };
            form.FormClosing += (_, e) => e.Cancel = true;
            Application.Run(form);
            return 0;
        }
        if (args[0] == "close-code")
        {
            // A window that exits with the requested code when it is closed.
            using var form = new Form { Text = args[1], Width = 350, Height = 150 };
            int code = int.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture);
            Application.Run(form);
            return code;
        }
        if (args[0] == "errflood")
        {
            Console.WriteLine("done");
            for (int i = 0; i < 64; i++) Console.Error.WriteLine(new string('E', 256));
            return 0;
        }
        if (args[0] == "--noprofile")
        {
            // Stands in for an approved shell: records how it was called and returns the requested code.
            string log = Environment.GetEnvironmentVariable("TALOSSTEP_SHELL_LOG")!;
            File.AppendAllText(log, string.Join("|", args.Skip(1)) + "|cwd=" + Path.GetFileName(Environment.CurrentDirectory) +
                "|id=" + Environment.GetEnvironmentVariable("TALOSSTEP_ATTEMPT_ID") + "\n");
            return int.Parse(Environment.GetEnvironmentVariable("TALOSSTEP_SHELL_EXIT") ?? "0", System.Globalization.CultureInfo.InvariantCulture);
        }
        if (args[0] == "flood")
        {
            for(int i=0;i<2048;i++)
            {
                Console.WriteLine(new string('O',256));
                Console.Error.WriteLine(new string('E',256));
            }
            return 7;
        }
        if (args[0] == "describe")
        {
            // Records where it was started, the attempt token it received and each argument as it arrived.
            File.WriteAllText(args[1], "cwd=" + Environment.CurrentDirectory + "\nid=" + Environment.GetEnvironmentVariable("TALOSSTEP_ATTEMPT_ID") +
                "\nargs=" + string.Join("|", args.Skip(2)) + "\n");
            return 0;
        }
        if (args[0] == "print") { Console.Write(args[1]); return 0; }
        if (args[0] == "tree")
        {
            // Starts a child of its own, records which process it is and then waits.
            using var child = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, "pause") { UseShellExecute = false })!;
            File.WriteAllText(args[1] + ".tmp", child.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            File.Move(args[1] + ".tmp", args[1]);
            Thread.Sleep(15000);
            return 0;
        }
        if (args[0] == "pause") { Thread.Sleep(15000); return 0; }
        if (args[0] == "exit") return int.Parse(args[1]);
        if (args[0] == "write") { File.AppendAllText(args[1], args[2] + "\n"); return 0; }
        if (args[0] == "marker")
        {
            var id = Environment.GetEnvironmentVariable("TALOSSTEP_ATTEMPT_ID")!;
            var file = Path.Combine(AppContext.BaseDirectory, "scripts", $".talosstep-{id}.ready");
            return File.Exists(file) && File.ReadAllText(file).Trim() == id ? 0 : 5;
        }
        return 99;
    }

    private static void Check(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException(label);
        Console.WriteLine("OK  " + label);
    }

    private static async Task<Exception> ExpectFailureAsync(Func<Task> action)
    {
        try { await action(); }
        catch (Exception failure) { return failure; }
        throw new Exception("The expected failure did not occur.");
    }

    private static async Task<int> RunChecksAsync(string? bash)
    {
        string exe = Environment.ProcessPath!;
        if (!Path.GetFileNameWithoutExtension(exe).Equals("TalosStep.Lifecycle.Checks", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Run the apphost executable for this project.");
        var root = Directory.CreateTempSubdirectory("desktop test ");
        string file = Path.Combine(root.FullName, "events.txt");
        string[] appArgs = ["write", file, "app"];
        TimeSpan limit = TimeSpan.FromSeconds(10);
        string title = "Test window " + Guid.NewGuid().ToString("N");
        var events = new List<LifecycleEvent>();
        try
        {
            var normal = ApplicationLifecycle.Configure()
                .BeforeLaunch(a => a.Run(exe, "write", file, "prepare & start")
                    .Start(exe, "window", title).WaitForWindow(title, limit))
                .AfterExit(d => d.Run(exe, "write", file, "archive")
                    .Run(exe, "write", file, "clean"))
                .Build();
            await normal.RunAsync(exe, appArgs, onEvent: events.Add);
            Check(File.ReadAllLines(file).SequenceEqual(new[] { "prepare & start", "app", "archive", "clean" }),
                "command order, main window readiness and arguments containing spaces");
            Check(events.Select(e => e.State).SequenceEqual(new[] {
                "Passed", "Ready", "Started", "Exited", "Passed", "Passed", "Exited" }),
                "post-exit commands run before dependency cleanup");
            File.WriteAllText(file, "");
            events.Clear();
            var delay = TimeSpan.FromMilliseconds(450);
            await ApplicationLifecycle.Configure()
                .BeforeLaunch(a => a.Start(exe, "pause").WaitFor(delay))
                .Build().RunAsync(exe, ["exit","0"], onEvent: events.Add);
            Check(events[0].Duration >= delay && events[^1].Phase == "Cleanup", "fixed delay and cleanup");

            var fail = await ExpectFailureAsync(() => ApplicationLifecycle.Configure()
                .BeforeLaunch(a => a.Run(exe, "write", file, "should not run"))
                .AfterExit(d => d.Run(Path.Combine(root.FullName, "missing.exe")))
                .Build().RunAsync(exe, appArgs));
            Check(fail is FileNotFoundException && File.ReadAllText(file) == "", "file validation before launch");

            using var stop = new CancellationTokenSource();
            fail = await ExpectFailureAsync(() => ApplicationLifecycle.Configure()
                .BeforeLaunch(a => a.WaitUntil(() => { stop.Cancel(); return false; }, limit))
                .AfterExit(d => d.Run(exe, "write", file, "should not run"))
                .Build().RunAsync(exe, appArgs, cancellationToken: stop.Token));
            Check(fail is OperationCanceledException && File.ReadAllText(file) == "", "cancellation during setup");

            fail = await ExpectFailureAsync(() => ApplicationLifecycle.Configure()
                .BeforeLaunch(a => a.Run(exe, "exit", "7"))
                .AfterExit(d => d.Run(exe, "write", file, "post"))
                .Build().RunAsync(exe, appArgs));
            Check(fail.Message.Contains("CommandFailed") && File.ReadAllText(file) == "", "failed setup prevents launch");

            fail = await ExpectFailureAsync(() => ApplicationLifecycle.Configure()
                .BeforeLaunch(a => a.Start(exe, "exit", "0").WaitForWindow(title, limit))
                .Build().RunAsync(exe, appArgs));
            Check(fail.Message.Contains("DependencyExited") && File.ReadAllText(file) == "", "early dependency exit");

            events.Clear();
            fail = await ExpectFailureAsync(() => ApplicationLifecycle.Configure()
                .BeforeLaunch(a => a.Start(exe, "pause").WaitForWindow(title, TimeSpan.FromMilliseconds(450)))
                .Build().RunAsync(exe, appArgs, onEvent: events.Add));
            Check(fail is TimeoutException && events[^1].Phase == "Cleanup" && File.ReadAllText(file) == "",
                "readiness timeout prevents launch");

            fail = await ExpectFailureAsync(() => ApplicationLifecycle.Configure()
                .AfterExit(d => d.Run(exe, "exit", "6").Run(exe, "write", file, "last"))
                .Build().RunAsync(exe, ["exit","2"]));
            Check(fail.Message.Contains("ApplicationFailed") && fail.Data["SecondaryErrors"] is Exception[] errors
                && errors.Length == 1 && File.ReadAllText(file) == "last\n", "primary failure preserved and second post-exit command attempted");

            fail = await ExpectFailureAsync(() => ApplicationLifecycle.Configure()
                .AfterExit(d => d.Run(exe, "exit", "7"))
                .Build().RunAsync(exe, ["exit","0"]));
            Check(fail.Message.Contains("CommandFailed"), "mandatory post-exit command");

            File.WriteAllText(file, "");
            using var cancel = new CancellationTokenSource();
            fail = await ExpectFailureAsync(() => ApplicationLifecycle.Configure()
                .AfterExit(d => d.Run(exe, "write", file, "post"))
                .Build().RunAsync(exe, ["pause"], cancellationToken: cancel.Token,
                    onEvent: e => { if (e.State == "Started") cancel.Cancel(); }));
            Check(fail is OperationCanceledException && File.ReadAllText(file) == "post\n",
                "post-exit commands run after cancellation");

            File.WriteAllText(file, "");
            fail = await ExpectFailureAsync(() => ApplicationLifecycle.Configure()
                .AfterExit(d => d.Run(exe, "write", file, "post"))
                .Build().RunAsync(exe, ["pause"],
                    test: (_, _) => Task.FromException(new Exception("AssertionFailed"))));
            Check(fail.Message == "AssertionFailed" && File.ReadAllText(file) == "post\n",
                "post-exit commands run after a callback failure");

            int reads = 0;
            await ApplicationLifecycle.Configure()
                .BeforeLaunch(a => a.WaitUntil(() => ++reads == 2, limit))
                .Build().RunAsync(exe, ["exit","0"]);
            Check(reads == 2, "custom readiness condition");

            if (bash != null)
            {
                var scripts = Path.Combine(AppContext.BaseDirectory, "scripts");
                var sh = ApplicationLifecycle.Configure().UseBash(bash)
                    .BeforeLaunch(a => a.Run(Path.Combine(scripts,"prepare.sh")))
                    .AfterExit(d => d.Run(Path.Combine(scripts,"finalize.sh")))
                    .Build();
                await sh.RunAsync(exe, ["marker"]);
                Check(true, "Bash scripts run before launch and after exit");
            }
            else Console.WriteLine("Optional Bash check skipped. Pass --bash followed by the path to bash.exe.");
            return 0;
        }
        finally { File.Delete(file); root.Delete(); }
    }

    /// <summary>A menu like the ones of large applications: a window without a title whose owner is a hidden window, not the main window.</summary>
    private sealed class Menu : Form
    {
        public Menu() => (FormBorderStyle, ShowInTaskbar, StartPosition) = (FormBorderStyle.None, false, FormStartPosition.Manual);

        protected override CreateParams CreateParams
        {
            get
            {
                var values = base.CreateParams;
                values.ExStyle |= 0x80;
                return values;
            }
        }
    }

    /// <summary>A button of a bar. It has no window of its own, and it needs time to say its name.</summary>
    private sealed class SlowButton(string text) : ToolStripButton(text)
    {
        protected override AccessibleObject CreateAccessibilityInstance() => new Description(this);

        private sealed class Description(SlowButton button) : ToolStripItemAccessibleObject(button)
        {
            public override string? Name
            {
                get
                {
                    Thread.Sleep(200);
                    return base.Name;
                }
                set => base.Name = value;
            }
        }
    }

    /// <summary>A control inside a window of another process.</summary>
    private sealed class Guest(nint place) : Panel
    {
        protected override CreateParams CreateParams
        {
            get
            {
                var values = base.CreateParams;
                values.Parent = place;
                return values;
            }
        }
    }
}
