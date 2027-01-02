using System.Reflection;

namespace TalosStep;

/// <summary>
/// The settings of a test project. Write one class like this in the project. Every feature uses it, and a new feature never changes it.
/// </summary>
/// <remarks>
/// <para>
/// A relative application path starts at the folder of the test program. The file <c>talosstep.json</c> of that folder is read first when it
/// exists, so the calls in <see cref="Configure"/> override it.
/// </para>
/// </remarks>
/// <example>
/// The only settings of a project.
/// <code language="csharp">
/// public class Setup : TalosSetup
/// {
///     protected override void Configure(SuiteBuilder suite) => suite
///         .Application("Shop.exe")
///         .MainWindow("Discount calculator")
///         .StepTimeout(TimeSpan.FromSeconds(5))
///         .Evidence(evidence => evidence.ScreenshotOnFailure());
/// }
/// </code>
/// </example>
public abstract class TalosSetup
{
    /// <summary>Chooses the application, its window, the time limits and the evidence.</summary>
    /// <param name="suite">Receives the settings. Do not call <c>Build</c>, because the library does it.</param>
    protected abstract void Configure(SuiteBuilder suite);

    /// <summary>Creates the suite that all the features share.</summary>
    /// <param name="folder">The folder of the test program.</param>
    /// <returns>The suite.</returns>
    /// <exception cref="FeatureProblem">A setting is not valid.</exception>
    internal Suite Build(string folder)
    {
        string file=Path.Combine(folder,"talosstep.json");
        try
        {
            var suite=Talos.Configure(File.Exists(file) ? file : null);
            Configure(suite);
            return suite.From(folder).Build();
        }
        catch(Exception failure)
        {
            throw new FeatureProblem($"The settings in the class {GetType().Name} do not work: {failure.Message}",failure);
        }
    }

    /// <summary>Finds the settings of a test project and creates them.</summary>
    /// <param name="types">The types of the project.</param>
    /// <returns>The settings.</returns>
    /// <exception cref="FeatureProblem">The project has no settings, or has more than one.</exception>
    internal static TalosSetup Find(IEnumerable<Type> types)
    {
        var found=types.Where(type=>!type.IsAbstract && type.IsSubclassOf(typeof(TalosSetup))).OrderBy(type=>type.FullName,StringComparer.Ordinal).ToArray();
        return found.Length switch
        {
            1 => (TalosSetup)Activator.CreateInstance(found[0],nonPublic:true)!,
            0 => throw new FeatureProblem("This project has no settings. Create one file, for example Setup.cs, with a class that inherits from TalosSetup and names the application and its window."),
            _ => throw new FeatureProblem($"This project has more than one class with settings: {string.Join(", ",found.Select(type=>type.Name))}. Keep only one.")
        };
    }

    /// <inheritdoc cref="Find(IEnumerable{Type})"/>
    /// <param name="project">The test assembly.</param>
    internal static TalosSetup Find(Assembly project)=>Find(project.GetTypes());
}
