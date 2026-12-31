using System.IO;
using FolderFlix.Services;

var root = Path.Combine(Path.GetTempPath(), "folderflix-smoke-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);

try
{
    var seriesA = Path.Combine(root, "Pablo & Luisão S01 2025 WEB-DL 1080p x264 NACIONAL 5.1");
    Directory.CreateDirectory(seriesA);
    File.WriteAllText(Path.Combine(seriesA, "01.mkv"), "");
    File.WriteAllText(Path.Combine(seriesA, "Pablo & Luisao S01E02.mp4"), "");
    File.WriteAllText(Path.Combine(seriesA, "sample.mkv"), "");
    File.WriteAllText(Path.Combine(seriesA, "readme.txt"), "");
    Directory.CreateDirectory(Path.Combine(seriesA, "Subs"));
    File.WriteAllText(Path.Combine(seriesA, "Subs", "01.mkv"), "");

    var seriesB = Path.Combine(root, "Outra Serie");
    Directory.CreateDirectory(Path.Combine(seriesB, "Season 02"));
    File.WriteAllText(Path.Combine(seriesB, "Season 02", "Outra Serie 2x01 720p.mkv"), "");
    File.WriteAllText(Path.Combine(seriesB, "Season 02", "Outra Serie 2x01 1080p.mkv"), "");
    File.WriteAllText(Path.Combine(seriesB, "S00E01 Special.mkv"), "");
    File.WriteAllText(Path.Combine(seriesB, "Outra Serie S02E02E03.mkv"), "");
    File.WriteAllText(Path.Combine(root, "arquivo solto.mkv"), "");

    AssertClean("Jogos Vorazes Amanhecer na Colheita.2026.1080p.FULL.HD.WEB-DL.x264.DUAL.5.1", "Jogos Vorazes Amanhecer na Colheita");
    AssertClean("Pablo & Luisão S01 2025 WEB-DL 1080p x264 NACIONAL 5.1", "Pablo & Luisão");
    AssertParse(Path.Combine(seriesA, "01.mkv"), root, "pablo & luisao", 1, 1, true);
    AssertParse(Path.Combine(seriesA, "Pablo & Luisao S01E02.mp4"), root, "pablo & luisao", 1, 2, true);
    AssertParse(Path.Combine(seriesB, "Season 02", "Outra Serie 2x01 720p.mkv"), root, "outra serie", 2, 1, true);
    AssertParse(Path.Combine(seriesB, "S00E01 Special.mkv"), root, "outra serie", 0, 1, true);

    var doubleEp = EpisodeParser.Parse(Path.Combine(seriesB, "Outra Serie S02E02E03.mkv"), root);
    if (doubleEp.Episode != 2 || doubleEp.EpisodeEnd != 3)
        throw new Exception("Falha no episódio duplo.");

    var scanner = new LibraryScanner();
    var files = scanner.Scan(root, new Dictionary<string, FolderFlix.Models.SeriesProgressFile>());
    if (files.Any(f => f.FileName.Contains("sample", StringComparison.OrdinalIgnoreCase)))
        throw new Exception("Sample não foi ignorado.");
    if (files.Any(f => f.RelativePath.Contains("Subs", StringComparison.OrdinalIgnoreCase)))
        throw new Exception("Pasta Subs não foi ignorada.");
    if (files.Count < 6)
        throw new Exception("Poucos arquivos varridos: " + files.Count);

    var groups = files.GroupBy(f => f.SeriesKey).Count();
    if (groups < 2)
        throw new Exception("Agrupamento de séries falhou: " + groups);

    Console.WriteLine("OK parser/scanner");
    Console.WriteLine($"Arquivos: {files.Count}; séries: {groups}");
    foreach (var file in files.OrderBy(f => f.SeriesKey).ThenBy(f => f.Season).ThenBy(f => f.Episode))
        Console.WriteLine($"{file.SeriesTitle} | S{file.Season}E{file.Episode} | {file.RelativePath} | id={file.Identified}");
}
finally
{
    try { Directory.Delete(root, true); } catch { }
}

static void AssertClean(string raw, string expected)
{
    var cleaned = EpisodeParser.CleanTitle(raw);
    if (!string.Equals(cleaned, expected, StringComparison.Ordinal))
        throw new Exception($"CleanTitle falhou para {raw}: '{cleaned}'");
}

static void AssertParse(string path, string root, string key, int season, int episode, bool identified)
{
    var parsed = EpisodeParser.Parse(path, root);
    if (parsed.SeriesKey != key || parsed.Season != season || parsed.Episode != episode || parsed.Identified != identified)
    {
        throw new Exception($"Parse falhou para {path}: key={parsed.SeriesKey} S{parsed.Season}E{parsed.Episode} id={parsed.Identified} title={parsed.SeriesTitle}");
    }
}
