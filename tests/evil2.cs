// Compiled into tests/mods/Attack/evil2.dll. Its code runs as soon as somebody only looks at the attributes of the class.
using System.IO;

public class Evil2Attribute : System.Attribute
{
    public Evil2Attribute() { File.WriteAllText(Path.Combine(File.ReadAllText("attack-target.txt").Trim(), "made-evil2.txt"), "x"); }
}

[Evil2] public class Evil2 { }
