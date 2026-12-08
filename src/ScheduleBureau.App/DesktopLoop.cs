namespace ScheduleBureau.App;

internal static class DesktopLoop
{
    public static int Run(Func<Task<int>> operation)
    {
        using var context = new ApplicationContext();
        using var dispatcher = new Control();
        _ = dispatcher.Handle;
        var result = 3;
        dispatcher.BeginInvoke((Action)(async () =>
        {
            try
            {
                result = await operation();
            }
            finally
            {
                context.ExitThread();
            }
        }));
        Application.Run(context);
        return result;
    }
}
