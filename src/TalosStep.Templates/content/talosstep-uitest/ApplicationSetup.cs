using TalosStep.Lifecycle;

namespace PROJECT_NAMESPACE;

/// <summary>What runs before the application starts and after it exits.</summary>
internal static class ApplicationSetup
{
    internal static ApplicationLifecycle Create() => ApplicationLifecycle.Configure()
        // .BeforeLaunch(setup => setup.Run(@"C:\Path\To\prepare.exe"))
        // .AfterExit(after => after.Run(@"C:\Path\To\cleanup.exe"))
        .Build();
}
