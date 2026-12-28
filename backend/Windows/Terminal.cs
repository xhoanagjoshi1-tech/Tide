using System.Runtime.InteropServices;

// Tide has no console window of its own. Started from a terminal, it writes there.
static class Terminal
{
    const int Output = -11, Parent = -1;

    public static void Attach()
    {
        // Output that already goes to a file or to another program stays there.
        if (GetStdHandle(Output) is 0 or -1) AttachConsole(Parent);
    }

    [DllImport("kernel32.dll")] static extern nint GetStdHandle(int which);
    [DllImport("kernel32.dll")] static extern bool AttachConsole(int process);
}
