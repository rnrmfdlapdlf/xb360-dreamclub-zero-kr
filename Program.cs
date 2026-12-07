using System;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace DreamClubZeroKoreanPatcher
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            if (args.Length > 0)
            {
                // A WinExe may have redirected streams without a console handle.
                Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true });
                Console.SetError(new StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false)) { AutoFlush = true });
                string errorPath = null;
                try
                {
                    if ((args.Length == 2 || (args.Length == 3 && args[2] == "--cheats")) && args[0] == "--patch-iso")
                    {
                        // 원본 ISO 옆에 ISO 결과물을 만든다. xextool은 Assets\Tools에 들어 있는 것을 쓴다.
                        // --cheats를 주면 화면의 가라오케 치트 두 가지를 모두 켠다.
                        GameSource source = GameSource.TryDetect(Path.GetFullPath(args[1]));
                        if (source == null || source.Kind != GameSourceKind.Iso)
                            throw new ArgumentException("ISO 파일을 지정해 주세요.");
                        errorPath = source.Path + ".patch_error.txt";
                        string root = AppDomain.CurrentDomain.BaseDirectory;
                        PatchRequest request = new PatchRequest();
                        request.Source = source;
                        request.XexToolPath = Path.Combine(root, "Assets", "Tools", "xextool.exe");
                        request.OutputIso = true;
                        request.KaraokeAlwaysApprove = args.Length == 3;
                        request.KaraokeNoScoreLoss = args.Length == 3;
                        PatchRunner runner = new PatchRunner(root);
                        runner.LogReceived += Console.WriteLine;
                        foreach (string output in runner.Run(request)) Console.WriteLine(output);
                    }
                    else if ((args.Length == 2 || args.Length == 3) && args[0] == "--patch-dlc")
                    {
                        string input = Path.GetFullPath(args[1]);
                        errorPath = input + ".patch_error.txt";
                        DlcPatcher patcher = new DlcPatcher(AppDomain.CurrentDomain.BaseDirectory, Console.WriteLine);
                        if (Directory.Exists(input))
                        {
                            if (args.Length != 2) throw new ArgumentException("DLC 폴더 모드는 결과 경로를 지정하지 않습니다.");
                            Console.WriteLine(patcher.RunFolder(input));
                        }
                        else Console.WriteLine(patcher.Run(input, args.Length == 3 ? Path.GetFullPath(args[2]) : null));
                    }
                    else if ((args.Length == 5 || args.Length == 6) && (args[0] == "--run-pipeline" || args[0] == "--patch-files"))
                    {
                        string output = Path.GetFullPath(args[4]);
                        errorPath = output + ".error.txt";
                        string work = args.Length == 6 ? Path.GetFullPath(args[5]) : output + ".work";
                        PatchPipeline pipeline = new PatchPipeline(Path.GetFullPath(args[1]), Console.WriteLine, null, null);
                        if (args[0] == "--patch-files") pipeline.BuildPatchFiles(Path.GetFullPath(args[2]), Path.GetFullPath(args[3]), output, work);
                        else pipeline.Run(Path.GetFullPath(args[2]), Path.GetFullPath(args[3]), output, work);
                    }
                    else
                    {
                        Console.Error.WriteLine("Usage: DreamClubZeroKoreanPatcher --patch-iso <iso> [--cheats]\n" +
                            "  --patch-dlc <dlc-file-or-folder> [output-file]\n" +
                            "  --run-pipeline <app-root> <game-root> <xextool> <output-iso> [work-root]\n" +
                            "  --patch-files <app-root> <game-root> <xextool> <output-folder> [artifacts-folder]");
                        Environment.ExitCode = 2;
                        return;
                    }
                    Environment.ExitCode = 0;
                }
                catch (Exception error)
                {
                    Console.Error.WriteLine(error.Message);
                    if (errorPath != null)
                    {
                        try { File.WriteAllText(errorPath, error.ToString(), new UTF8Encoding(false)); }
                        catch { }
                    }
                    Environment.ExitCode = 1;
                }
                return;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
