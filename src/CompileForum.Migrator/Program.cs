using System.Text;
using CompileForum.Migrator;
using Microsoft.Extensions.Configuration;

Console.OutputEncoding = Encoding.UTF8;
var command = args.FirstOrDefault() ?? string.Empty;

// 連線字串含密碼時請用環境變數 COMPILE_MIGRATOR_SOURCE、COMPILE_MIGRATOR_TARGET，避免留在命令列紀錄
var settings = new ConfigurationBuilder()
    .AddEnvironmentVariables("COMPILE_MIGRATOR_")
    .AddCommandLine(args.Skip(1).Where(a => a.Contains('=')).ToArray())
    .Build();

string Required(string name) => settings[name] is { Length: > 0 } value
    ? value
    : throw new ArgumentException($"缺少參數 --{name.ToLowerInvariant()}=…（或環境變數 COMPILE_MIGRATOR_{name.ToUpperInvariant()}）");

try
{
    switch (command)
    {
        case "migrate":
            var mask = args.Contains("--mask");
            if (mask == args.Contains("--production"))
            {
                Console.Error.WriteLine("請明確指定 --mask（開發測試用，遮罩帳號、Email、電話）或 --production（正式搬移，保留真實資料），二選一。");
                return 2;
            }

            return await new LegacyMigration(Required("source"), Required("target"), mask, settings["output"] ?? ".").RunAsync();
        case "verify-files":
            return await FileVerifier.RunAsync(Required("target"), Required("upload"), settings["output"] ?? ".");
        case "evaluate":
            return await MatchingEvaluator.RunAsync(Required("source"), int.Parse(settings["year"] ?? "2026", System.Globalization.CultureInfo.InvariantCulture), args.Contains("--samples"));
        default:
            Console.WriteLine("""
                用法：
                  migrate      --source=<舊資料庫> --target=<新資料庫> (--mask | --production) [--output=<報表資料夾>]
                  verify-files --target=<新資料庫> --upload=<舊 upload 資料夾> [--output=<報表資料夾>]
                  evaluate     --source=<舊資料庫> [--year=2026] [--samples]
                """);
            return 2;
    }
}
catch (ArgumentException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 2;
}
