using System.IO.Pipes;

namespace Gta6ModManager.App.Services;

// One running copy per user. A second launch asks the first to show its window and exits;
// this is also how to get the window back when the desktop has no system tray.
// The installer uses the same pipe to ask a running copy to quit before replacing or removing it.
internal static class SingleInstance
{
    private const byte ActivateMessage = 1;
    private const byte QuitMessage = 2;

    private static readonly string PipeName = $"GTA6-Mod-Manager-{Environment.UserName}";

    // True in the copy that owns the pipe (the normal app), so it never asks itself to quit.
    public static bool IsListening { get; private set; }

    public static bool TrySignalExisting() => TrySend(ActivateMessage);

    // Returns true if a running copy was found and asked to quit; waits briefly for it to go.
    public static async Task<bool> AskExistingToQuitAsync()
    {
        if (IsListening || !TrySend(QuitMessage))
            return false;

        await Task.Delay(1500);
        return true;
    }

    private static bool TrySend(byte message)
    {
        try
        {
            // CurrentUserOnly: only talk to a pipe owned by this user, so another account can't pose as the app.
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(300);
            client.WriteByte(message);
            client.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void Listen(Action onActivate, Action onQuit)
    {
        IsListening = true;
        Task.Run(async () =>
        {
            var failures = 0;
            while (failures < 5)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(
                        PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly); // other users can't connect and send Quit
                    await server.WaitForConnectionAsync();
                    failures = 0;

                    var message = server.ReadByte();
                    if (message == QuitMessage)
                        onQuit();
                    else
                        onActivate();
                }
                catch
                {
                    // e.g. a stale pipe; retry a few times, then run without single-instance support.
                    failures++;
                    await Task.Delay(1000);
                }
            }
        });
    }
}
