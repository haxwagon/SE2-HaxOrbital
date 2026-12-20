using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Keen.VRage.ContentPipeline.Builder.DCS;
using Keen.VRage.Core;
using Keen.VRage.Platform.Windows;

// Resolve SDK dependencies in place. Keep generated settings and logs beside this tool.
var editor = Path.GetFullPath(args[0]);
AssemblyLoadContext.Default.Resolving += (context, id) =>
{
    var path = Path.Combine(editor, id.Name + ".dll");
    return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
};
AssemblyLoadContext.Default.ResolvingUnmanagedDll += (_, name) =>
    NativeLibrary.TryLoad(Path.Combine(editor, Path.GetFileNameWithoutExtension(name) + ".dll"), out var handle)
        ? handle : 0;
AppContext.SetData("Keen.VRage.Library.DefaultMetadataContextAssemblies", "VRage.ContentPipeline.Builder");
return Build(args[1..]);

// Register the SDK resolver before the JIT loads any SDK types.
[MethodImpl(MethodImplOptions.NoInlining)]
static int Build(string[] options)
{
    var settings = new CoreSettings
    {
        ApplicationName = "ContentPipelineTool",
        PlatformFactory = new VRageWindows(),
        CustomUserDataPath = Path.Combine(AppContext.BaseDirectory, "UserData"),
        SingleInstance = false,
        MaxLogsKept = 20
    };
    using var host = new ToolHost(in settings, options);
    if (!host.TryStartUp(options, out var code) || host.ProcessingDone)
        return (int)code;
    host.Run();
    return 0;
}
