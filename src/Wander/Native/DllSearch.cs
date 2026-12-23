using System.Runtime.InteropServices;

// Every library Wander calls by itself is one of Windows, in System32. Looked for beside Wander.exe first, a file such as rstrtmgr.dll left in Downloads by
// another download would run inside Wander, and with administrator rights during "Try again as administrator".
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
