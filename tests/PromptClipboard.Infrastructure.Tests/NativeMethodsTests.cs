namespace PromptClipboard.Infrastructure.Tests;

using PromptClipboard.Infrastructure.Platform;
using System.Reflection;
using System.Runtime.InteropServices;

public sealed class NativeMethodsTests
{
    /// <summary>A wrong DLL name compiles and fails only when the function is called, which may be a rare path.</summary>
    [Fact]
    public void Imports_AllExistInTheirDll()
    {
        const BindingFlags all = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var imports = typeof(Win32ClipboardService).Assembly.GetTypes()
            .SelectMany(t => t.GetMethods(all))
            .Where(m => m.GetCustomAttribute<DllImportAttribute>() != null)
            .ToList();
        Assert.True(imports.Count > 20, $"Only {imports.Count} imports found");

        var missing = imports.Where(m =>
        {
            var import = m.GetCustomAttribute<DllImportAttribute>()!;
            return !NativeLibrary.TryLoad(import.Value, out var dll)
                || !new[] { "", "W", "A" }.Any(suffix => NativeLibrary.TryGetExport(dll, import.EntryPoint + suffix, out _));
        });

        Assert.Empty(missing.Select(m => m.GetCustomAttribute<DllImportAttribute>()!.EntryPoint));
    }
}
