using System;
using SdzDiskHelm.Windows.Changes;

namespace SdzDiskHelm.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // 同一个自包含 exe 既是主程序，也是按需提权的高权限助手：
        // 提权进程只跑 HelperRunner，不创建 WPF Application / 主窗口。
        if (args.Length >= 2 && args[0] == "--helper")
        {
            return HelperRunner.Run(args[1..]);
        }

        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
