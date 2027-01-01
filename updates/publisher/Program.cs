using System.Globalization;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
try
{
    if (args is ["--self-test"]) Checks.Run();
    else if (args is ["--help"] or [])
    {
        Console.WriteLine("YueCiPublisher --version X.Y.Z --input <发行包目录> --output <空目录> --key <PKCS8 DER> [--notes <更新说明>] [--from A.B.C,D.E.F] [--public <SPKI DER>]");
        Console.WriteLine("YueCiPublisher --self-test");
        if (args.Length == 0) return 1;
    }
    else new Publisher(Options.Parse(args)).Run();
    return 0;
}
catch (Exception e)
{
    Console.Error.WriteLine($"未生成可发布的更新包。{e.Message}");
    return 1;
}

record Options(string Version, string Input, string Output, string Key, string? PublicKey, string Notes, string[] From)
{
    public static Options Parse(string[] args)
    {
        var options = new Dictionary<string,string>();
        var from = new List<string>();
        for (int i = 0; i < args.Length; i += 2)
        {
            string flag = args[i];
            if (i + 1 == args.Length || string.IsNullOrWhiteSpace(args[i+1]) || args[i+1].StartsWith("--"))
                throw new ArgumentException($"缺少参数值 {flag}");
            if (flag == "--from") from.AddRange(args[i+1].Split(',', StringSplitOptions.TrimEntries));
            else if (flag is not ("--version" or "--input" or "--output" or "--key" or "--public" or "--notes")
                || !options.TryAdd(flag,args[i+1]))
                throw new ArgumentException($"未知或重复参数 {flag}");
        }
        string Required(string flag) => options.TryGetValue(flag, out var value) ? value :
            throw new ArgumentException($"需要 {flag}");
        static System.Version ParseVersion(string value) =>
            System.Version.TryParse(value,out var v) && v.Build >= 0 && v.Revision == -1 &&
            v.Major <= 65535 && v.Minor <= 65535 && v.Build <= 65535 && v.ToString() == value
                ? v : throw new ArgumentException($"版本号应使用 X.Y.Z 形式，收到 {value}");
        var version = ParseVersion(Required("--version"));
        if (from.Any(x=>ParseVersion(x)>=version))
            throw new ArgumentException("所有 --from 版本都应早于目标版本");
        string notes = options.GetValueOrDefault("--notes","");
        if (notes.Length > 1000) throw new ArgumentException("更新说明不能超过 1000 个字符");
        return new(version.ToString(),Path.GetFullPath(Required("--input")),Path.GetFullPath(Required("--output")),
            Required("--key"),options.GetValueOrDefault("--public"),notes,from.Distinct().ToArray());
    }
}
