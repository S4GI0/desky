using System.Runtime.InteropServices;

// Native Windows libraries are loaded from the Windows system folder only, never from the program folder or the current one.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
