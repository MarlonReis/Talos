using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml;
using System.Xml.Linq;

namespace TalosStep.Demo;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var app=new Application();
        var window=args.Contains("--registration") ? Registration() : args.Contains("--controls") ? Controls() : Validator();
        if(!args.Contains("--splash")) return app.Run(window);
        var splash=Identify(new Window {Title="Starting",Width=290,Height=145,
            Content=new TextBlock {Text="Preparing the validator",Margin=new Thickness(16)}},"Startup");
        var delay=new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromMilliseconds(750) };
        delay.Tick+=(_,_)=>
        {
            delay.Stop();
            app.MainWindow=window;
            window.Show();
            splash.Close();
        };
        splash.Loaded+=(_,_)=>delay.Start();
        return app.Run(splash);
    }

    private static T Identify<T>(T element,string id,string? label=null) where T:FrameworkElement
    {
        AutomationProperties.SetAutomationId(element,id);
        if(label!=null) AutomationProperties.SetName(element,label);
        return element;
    }

    private static Window Shell(string title,UIElement content,double width=640,double height=400)
    {
        var window=new Window { Title=title,Width=width,Height=height,Content=content,WindowStartupLocation=WindowStartupLocation.CenterScreen };
        return Identify(window,"MainWindow");
    }

    // Two panels that both have a Save button. Saving asks for a confirmation in an owned dialog, and only that confirmation counts as a save.
    private static IEnumerable<GroupBox> SavePanels(Window owner,TextBlock state)
    {
        foreach(var title in new[]{"Address","Contact"})
        {
            int saves=0;
            var save=new Button {Content="Save",Width=120,Height=40};
            var counter=new TextBlock {Text=title+" saves: 0",Margin=new Thickness(0,8,0,0)};
            var body=new StackPanel();
            body.Children.Add(save);
            body.Children.Add(counter);
            var group=Identify(new GroupBox {Content=body,Header=title,Margin=new Thickness(8)},title,title);
            save.Click+=(_,_) =>
            {
                var yes=new Button {Content="Yes",Width=100,Height=32};
                // WPF names a window after its content unless the name is set explicitly.
                var dialog=Identify(new Window {Title="Confirmation",Content=yes,Owner=owner,Width=260,Height=140},
                    "ConfirmationDialog","Confirmation");
                yes.Click+=(_,_)=>
                {
                    state.Text=title+" saved";
                    counter.Text=title+" saves: "+(++saves);
                    dialog.Close();
                };
                dialog.Show();
            };
            yield return group;
        }
    }

    private static Window Validator()
    {
        var body=new StackPanel {Margin=new Thickness(28)};
        var window=Shell("XML Validator",body);
        var path=Identify(new TextBox {Height=32,Padding=new Thickness(5)},"XmlPath","XML file");
        var button=Identify(new Button {Content="Validate",Width=125,Height=36,HorizontalAlignment=HorizontalAlignment.Left,
            Margin=new Thickness(0,16,0,16),Foreground=Brushes.White,Background=Brushes.MidnightBlue},"Validate");
        var status=Identify(new TextBlock {FontWeight=FontWeights.SemiBold,FontSize=19},"Status");
        var message=Identify(new TextBlock {FontSize=16},"Message");
        var clicks=Identify(new TextBlock {Text="Clicks: 0",Margin=new Thickness(0,12,0,0)},"Clicks");
        body.Children.Add(new TextBlock {Text="XML Validator",FontSize=24,Margin=new Thickness(0,0,0,20)});
        body.Children.Add(new Label {Content="XML file",Target=path});
        body.Children.Add(path);
        body.Children.Add(button);
        body.Children.Add(status);
        body.Children.Add(message);
        body.Children.Add(clicks);
        int count=0;
        button.Click+=(_,_) =>
        {
            clicks.Text=$"Clicks: {++count}";
            var result=Validate(path.Text);
            status.Text=result=="XML validated" ? "Accepted" : "Rejected";
            message.Text=result;
        };
        return window;
    }

    private static string Validate(string file)
    {
        try
        {
            using var input=File.OpenRead(file);
            using var reader=XmlReader.Create(input,new XmlReaderSettings
            {
                DtdProcessing=DtdProcessing.Prohibit, XmlResolver=null,MaxCharactersInDocument=1_000_000
            });
            var root=XDocument.Load(reader).Root;
            return root!=null && root.Name=="Demo" && !string.IsNullOrWhiteSpace((string?)root.Attribute("id"))
                ? "XML validated" : "Invalid XML";
        }
        catch(FileNotFoundException){return "File not found";}
        catch(DirectoryNotFoundException){return "File not found";}
        catch(XmlException){return "Invalid XML";}
        catch(Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException){return "File unavailable";}
    }

    // One control for each UI Automation pattern the framework drives.
    private static Window Controls()
    {
        var panel=new StackPanel {Margin=new Thickness(12)};
        var right=new StackPanel {Margin=new Thickness(12)};
        var layout=new Grid();
        layout.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(1,GridUnitType.Star)});
        layout.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(1,GridUnitType.Star)});
        Grid.SetColumn(right,1);
        layout.Children.Add(panel);
        layout.Children.Add(right);
        var window=Shell("Controls",layout,900,520);
        var state=Identify(new TextBlock {Text="Idle"},"State");
        var name=Identify(new TextBox {Text="initial",Height=26},"Name","Name");
        var locked=Identify(new TextBox {Text="fixed",IsReadOnly=true,Height=26},"Locked","Locked");
        var countries=Identify(new ListBox {Height=62},"Countries","Countries");
        foreach(var country in new[]{"Brazil","Chile","Peru"}) countries.Items.Add(country);
        countries.SelectionChanged+=(_,_)=>state.Text="Selected "+countries.SelectedItem;
        var agree=Identify(new CheckBox {Content="Agree"},"Agree","Agree");
        agree.Checked+=(_,_)=>state.Text="Agree on";
        agree.Unchecked+=(_,_)=>state.Text="Agree off";
        var maybe=Identify(new CheckBox {Content="Maybe",IsThreeState=true,IsChecked=null},"Maybe","Maybe");
        var disabled=Identify(new Button {Content="Disabled",IsEnabled=false},"Disabled","Disabled");
        var rows=new StackPanel();
        for(int i=0;i<30;i++) rows.Children.Add(new TextBlock {Text="Row "+i});
        var scroller=Identify(new ScrollViewer {Height=60,Content=rows,VerticalScrollBarVisibility=ScrollBarVisibility.Visible},"Scroller","Scroller");
        var plain=Identify(new TextBlock {Text="plain text"},"Plain","Plain");
        // A control whose name has an accent. The name is data from the tested application and is compared exactly.
        var localized=Identify(new Button {Content="Validação"},"Localized");
        var menu=Identify(new Menu(),"Menu","Menu");
        menu.Items.Add(new MenuItem {Header="File"});
        // A modal window that nobody asked for. The click returns at once, and the window then blocks its owner.
        var notice=Identify(new Button {Content="Open notice"},"Notice");
        notice.Click+=(_,_)=>window.Dispatcher.BeginInvoke(()=>
        {
            // The title bar of a window already has a button named Close, so this one needs another name.
            var close=new Button {Content="Dismiss",Width=100,Height=32};
            var dialog=Identify(new Window {Title="Notice",Content=close,Owner=window,Width=240,Height=120},"NoticeDialog","Notice");
            close.Click+=(_,_)=>dialog.Close();
            dialog.ShowDialog();
        });
        foreach(UIElement child in new UIElement[]{state,name,locked,countries,agree,maybe,disabled,scroller,plain,localized,menu,notice}) panel.Children.Add(child);
        foreach(var group in SavePanels(window,state)) right.Children.Add(group);
        return window;
    }

    private static Window Registration()
    {
        var panel=new StackPanel {Margin=new Thickness(18)};
        var window=Shell("Registration",panel);
        var state=new TextBlock {Text="Ready"};
        foreach(var group in SavePanels(window,state)) panel.Children.Add(group);
        panel.Children.Add(state);
        panel.Children.Add(new Button {Content="Validação",IsEnabled=true});
        return window;
    }
}
