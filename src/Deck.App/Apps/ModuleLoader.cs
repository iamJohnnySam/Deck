using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using Deck.Core.Apps;

namespace Deck.App.Apps;

/// <summary>Why a module could not be loaded, in words for the user.</summary>
public sealed class ModuleException(string message) : Exception(message);

/// <summary>Loads a module: a library that runs inside Deck and shows its panel in the toolbar.</summary>
public static class ModuleLoader
{
    /// <summary>The Deck that is running, which a module must be built for.</summary>
    public static Version Running { get; } = typeof(ModuleLoader).Assembly.GetName().Version!;

    /// <summary>The version of Deck that a module was built against, read without loading it; null when it uses none of Deck.</summary>
    public static Version? BuiltFor(string dllPath)
    {
        using var file = File.OpenRead(dllPath);
        using var pe = new PEReader(file);
        if (!pe.HasMetadata)
            return null;
        var metadata = pe.GetMetadataReader();
        return metadata.AssemblyReferences.Select(metadata.GetAssemblyReference)
            .Where(r => metadata.GetString(r.Name) is "Deck" or "Deck.Core").Select(r => r.Version).FirstOrDefault();
    }

    /// <summary>
    /// Makes the module's app, giving its constructor what it asks for from <paramref name="offered"/> and its own description.
    /// A module must be built for the Deck that runs it, as nothing promises that Deck's types stay the same between versions.
    /// </summary>
    public static IDeckApp Load(InstalledApp app, IReadOnlyList<object> offered, Version running)
    {
        var name = app.Manifest.Name;
        var entry = Path.Combine(app.Folder, app.Manifest.Entry);
        try
        {
            CheckVersion(entry, name, running);

            var assembly = new ModuleContext(app.Manifest.Id, app.Folder).FromFile(entry);
            var types = assembly.GetExportedTypes().Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IDeckApp).IsAssignableFrom(t)).ToList();
            if (types is not [var type])
                throw new ModuleException($"{name} must hold one app, and it holds {types.Count}.");
            if (type.GetConstructors() is not [var constructor])
                throw new ModuleException($"{name} must have one public constructor.");

            object[] given = [app.Manifest.Describe(app.Folder), .. offered];
            var arguments = constructor.GetParameters().Select(p =>
                given.FirstOrDefault(p.ParameterType.IsInstanceOfType) ?? throw new ModuleException($"{name} needs {p.ParameterType.Name}, which Deck does not offer.")).ToArray();
            return (IDeckApp)constructor.Invoke(arguments);
        }
        // A module runs with full trust, so anything it or its files throw while it is made keeps it off rather than stopping Deck.
        catch (Exception e) when (e is not ModuleException)
        {
            throw new ModuleException($"{name} could not be loaded: {(e as TargetInvocationException)?.InnerException?.Message ?? e.Message}");
        }
    }

    /// <summary>Refuses a module built for another Deck, before it is loaded or installed.</summary>
    public static void CheckVersion(string entry, string name, Version running)
    {
        var built = BuiltFor(entry) ?? throw new ModuleException($"{name} was not made for Deck.");
        if (built != running)
            throw new ModuleException($"{name} was made for Deck {built.ToString(3)}, and this is Deck {running.ToString(3)}. Add a version made for this one.");
    }

    /// <summary>
    /// One per module. Deck's own assemblies come from Deck, so the module's types are Deck's types; the module's other files
    /// are read into memory, so they are never locked and can be updated or removed while Deck runs.
    /// </summary>
    private sealed class ModuleContext(string id, string folder) : AssemblyLoadContext($"module {id}")
    {
        private static readonly HashSet<string> Deck = [.. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator).Select(Path.GetFileNameWithoutExtension).OfType<string>()];

        public Assembly FromFile(string path)
        {
            using var bytes = new MemoryStream(File.ReadAllBytes(path));
            return LoadFromStream(bytes);
        }

        protected override Assembly? Load(AssemblyName name)
        {
            var file = Path.Combine(folder, $"{name.Name}.dll");
            return Deck.Contains(name.Name!) || !File.Exists(file) ? null : FromFile(file);
        }
    }
}
