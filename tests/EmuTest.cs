using System; using System.Diagnostics; using System.IO; using System.Linq; using System.Threading;
// Stops a dummy "emulator" with the same shape as the real one: a start script that restarts its program for ever.
static class EmuTest
{
    static int Main(string[] a)
    {
        string root = a[0].TrimEnd('\\') + "\\"; Directory.CreateDirectory(root + "sdk"); Note.Dir = root;
        File.Copy(Environment.SystemDirectory + @"\PING.EXE", root + @"sdk\emulator.exe", true);
        File.WriteAllText(root + "start-emulator.ps1", "while ($true) { & '" + root + "sdk\\emulator.exe' -n 1000 127.0.0.1 | Out-Null; Start-Sleep -Milliseconds 200 }");
        Config.EmulatorRoot = root; Config.EmulatorTask = @"\no-such-task-" + Guid.NewGuid(); Config.DataDir = root + "data";
        int real = Process.GetProcessesByName("qemu-system-x86_64-headless").Length;
        Process.Start(new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File " + root + "start-emulator.ps1") { UseShellExecute = false, CreateNoWindow = true }); Thread.Sleep(3000);
        Func<int> count = () => Procs.List().Count(p => p.Path.StartsWith(root, StringComparison.OrdinalIgnoreCase));
        Console.WriteLine("dummy running: " + count()); bool ok = count() > 0, stopped = EmulatorSwitch.Stop(); Thread.Sleep(2000); int left = count();
        bool same = Process.GetProcessesByName("qemu-system-x86_64-headless").Length == real;
        Console.WriteLine("stopped=" + stopped + " left=" + left + " real emulator untouched=" + same); ok &= stopped && left == 0 && same; Console.WriteLine(ok ? "PASS" : "FAIL"); return ok ? 0 : 1;
    }
}
