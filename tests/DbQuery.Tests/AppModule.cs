using System.Runtime.CompilerServices;
using DbQuery.Firebird;


namespace DbQuery.Tests;

internal static class AppModule
{
    // Tests touch the Firebird provider before any app type: run the app's own startup registration first.
    [ModuleInitializer]
    internal static void Load() => RuntimeHelpers.RunModuleConstructor(typeof(FbSession).Module.ModuleHandle);
}
