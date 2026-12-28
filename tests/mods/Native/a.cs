namespace P { public class Mod {
    [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "getpid")] private static extern int Linux();
    [System.Runtime.InteropServices.DllImport("kernel32", EntryPoint = "GetCurrentProcessId")] private static extern int Windows();
    public static void OnLoad() { try { int id = System.IO.Path.DirectorySeparatorChar == '/' ? Linux() : Windows(); UnityEngine.Debug.Log("NATIVE reached " + (id > 0)); } catch (System.Exception e) { UnityEngine.Debug.Log("NATIVE held: " + e.Message); } } } }
