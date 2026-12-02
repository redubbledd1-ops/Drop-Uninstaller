namespace DropUninstaller.Services;

/// Runs STA-only COM work (e.g. Shell.Application, used by
/// RecycleBinContents) on a dedicated background STA thread instead of the
/// UI thread, so callers can await it without freezing the window. A plain
/// Task.Run thread-pool thread is MTA and can't host this kind of COM
/// object.
public static class StaTask
{
    public static Task<T> Run<T>(Func<T> func)
    {
        var tcs = new TaskCompletionSource<T>();

        var thread = new Thread(() =>
        {
            try
            {
                tcs.SetResult(func());
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();

        return tcs.Task;
    }
}
