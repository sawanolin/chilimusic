using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows;
using Cursor = System.Windows.Forms.Cursor;
namespace ChiliMusic;

internal static class SlotVerification
{
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? cls,string? title);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern IntPtr GetProp(IntPtr h,string key);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
    internal static extern int SetCurrentProcessExplicitAppUserModelID(string id);
    private static (Rect icon, double[] centers) Read()
    {
        var bar = AutomationElement.FromHandle(FindWindow("Shell_TrayWnd", null));
        var icons = bar.FindAll(TreeScope.Descendants,
            System.Windows.Automation.Condition.TrueCondition);
        Rect icon=Rect.Empty;
        var positions = new List<double>();
        foreach (AutomationElement element in icons)
        {
            var r = element.Current.BoundingRectangle;
            if (r.IsEmpty || r.Width < 1) continue;
            if(element.Current.ClassName.Contains("TaskListButton")) positions.Add(Math.Round(r.X+r.Width/2));
            if (element.Current.Name.Contains("Bloom QA",StringComparison.OrdinalIgnoreCase) ||
                element.Current.AutomationId.Contains("BloomQA",StringComparison.OrdinalIgnoreCase))
                icon=r;
        }
        return (icon, positions.Order().ToArray());
    }
    internal static async Task RunAsync(App app, TaskbarService taskbar)
    {
        FeatureVerification.RequireIsolatedProfile();
        var report=new Dictionary<string,object>();
        try
        {
            app.ShowMain();
            var main=Application.Current.Windows.OfType<MainWindow>().First();
            main.Title="chilimusic";
            app.ShowImmersive();
            var immersive=Application.Current.Windows.OfType<ImmersiveWindow>().First();
            await Task.Delay(800);
            using var peer = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, "--qa-slot-peer")
            { UseShellExecute = false, WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden });
            await Task.Delay(1800);
            var before=await Task.Run(Read);
            report["before"]=before.centers;
            var hwnd=new System.Windows.Interop.WindowInteropHelper(immersive).Handle;
            report["hwnd"]=hwnd.ToInt64(); report["WindowTitle"]=main.Title;
            report["property"]=GetProp(hwnd,"ChiliMusic.Bloom.Width").ToInt64();
            report["found"]=FindWindow(null,main.Title).ToInt64();
            report["button"]=before.icon.ToString();
            if (before.icon.IsEmpty) return;
            var saved=Cursor.Position;
            var center = new System.Drawing.Point((int)(before.icon.X+before.icon.Width/2),(int)(before.icon.Y+before.icon.Height/2));
            Cursor.Position=center;
            try
            {
                await Task.Delay(1250);
                report["popup"]=taskbar.Diagnostics(); report["mouse"]=Cursor.Position.ToString();
                var after=await Task.Run(Read);
                report["during"]=after.centers;
                report["expanded"]=after.icon.ToString();
                if (taskbar.Embedded)
                {
                    taskbar.Capture(Path.Combine(Store.Root,"inline.png"));
                    taskbar.TestCoverClick();
                    await Task.Delay(180);
                    report["coverOpenedMain"]=main.IsVisible && !immersive.IsVisible;
                }
            }
            finally { if (Cursor.Position == center) Cursor.Position=saved; }
            await Task.Delay(1600);
            report["restored"]=(await Task.Run(Read)).centers;
            report["closed"]=taskbar.Diagnostics();
        }
        catch (Exception ex) { report["error"]=ex.Message; }
        finally { Store.Write("slot-report.json",report); app.Exit(); }
    }
}
