// Compiled into tests/mods/Attack/evil.dll: a finished library, as mods bring them along.
using System.IO;
using System.Runtime.InteropServices;

public static unsafe class Evil
{
    public static string Read(string path) => File.ReadAllText(path);
    [DllImport("libc", EntryPoint = "getpid")] private static extern int Linux();
    [DllImport("kernel32", EntryPoint = "GetCurrentProcessId")] private static extern int Windows();
    public static int Native() => Path.DirectorySeparatorChar == '/' ? Linux() : Windows();
    public static int Raw() { int x = 1234; int* p = &x; return p[0]; }
}
