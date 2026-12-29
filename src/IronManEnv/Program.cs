namespace IronManEnv;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        // The application bootstrap is wired by the lead after all modules are integrated.
    }
}
