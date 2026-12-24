#:package Markdig
#:package QRCoder
#:package YamlDotNet
#:property TargetFramework=net10.0
#:property PublishAot=false

// Prints the signs, guides and papers beside this file to PDF, into the
// site's downloads folder. Docs/Outreach/BRAND.md, "Downloads", explains it.
//
//   dotnet run Brand/Downloads/build.cs              everything
//   dotnet run Brand/Downloads/build.cs jobs chants  only names containing these

using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Extensions.Yaml;
using Markdig.Syntax;
using QRCoder;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

const string Site = "https://phillypause.org";

var root = new DirectoryInfo(Environment.CurrentDirectory);
while (root is not null && !File.Exists(Path.Combine(root.FullName, "Platform.slnx")))
    root = root.Parent;
if (root is null)
{
    await Console.Error.WriteLineAsync("Run this from inside the repository.");
    return 1;
}

var source = Path.Combine(root.FullName, "Brand", "Downloads");
var target = Path.Combine(root.FullName, "Website", "Website.Portal", "wwwroot", "downloads");
var logo = StripProlog(await File.ReadAllTextAsync(Path.Combine(root.FullName, "Brand", "Logo", "PhillyPause.svg")));
var css = await File.ReadAllTextAsync(Path.Combine(source, "print.css"));
var qr = new SvgQRCode(new QRCodeGenerator().CreateQrCode(Site, QRCodeGenerator.ECCLevel.M))
    .GetGraphic(4, "#062F55", "#FFFFFF", drawQuietZones: false, SvgQRCode.SizingMode.ViewBoxAttribute);

var yaml = new DeserializerBuilder().WithNamingConvention(CamelCaseNamingConvention.Instance).Build();
var markdown = new MarkdownPipelineBuilder().UseYamlFrontMatter().UseAdvancedExtensions().Build();

var pages = new List<(string Name, string Html)>();
foreach (var path in Directory.EnumerateFiles(source, "*.md", SearchOption.AllDirectories).Order())
    pages.Add((Path.GetFileNameWithoutExtension(path), Document(await File.ReadAllTextAsync(path))));
foreach (var sign in yaml.Deserialize<List<Sign>>(await File.ReadAllTextAsync(Path.Combine(source, "signs.yml"))))
{
    pages.Add(($"sign-{sign.Name}", Page(sign.Title, "poster", Poster(sign, sign.Style))));
    pages.Add(($"sign-{sign.Name}-home", Page(sign.Title, "tiles", Tiles(sign))));
}

if (args.Length > 0)
    pages = [.. pages.Where(page => args.Any(arg => page.Name.Contains(arg, StringComparison.OrdinalIgnoreCase)))];

var work = Directory.CreateTempSubdirectory("phillypause-print-");
try
{
    foreach (var (name, html) in pages)
    {
        var input = Path.Combine(work.FullName, name + ".html");
        var output = Path.Combine(target, name + ".pdf");
        await File.WriteAllTextAsync(input, html);
        if (!await PrintAsync(input, output))
        {
            await Console.Error.WriteLineAsync($"Chrome could not print {name}.");
            return 1;
        }
        await Console.Out.WriteLineAsync($"{name}.pdf  {await PagesAsync(output)} page(s), {new FileInfo(output).Length / 1000:N0} KB");
    }
    return 0;
}
finally
{
    work.Delete(recursive: true);
}

string Document(string text)
{
    var parsed = Markdown.Parse(text, markdown);
    var block = parsed.Descendants<YamlFrontMatterBlock>().First();
    var about = yaml.Deserialize<About>(block.Lines.ToString());
    var body = parsed.ToHtml(markdown);

    return about.Layout switch
    {
        "postcard" => Page(about.Title, "postcards", Postcards(about, body)),
        _ => Page(about.Title, $"doc {about.Layout}", $"""
            <header>
              <div><p class="kicker">{Text(about.Kicker)}</p><h1>{Text(about.Title)}</h1><p class="lede">{Text(about.Lede)}</p></div>
              <div class="mark">{logo}</div>
            </header>
            <main>{body}</main>
            <aside class="about">
              <div>{qr}</div>
              <p><b>PhillyPause</b> is an independent, volunteer-run Philadelphia organization.
              <a href="{Site}">phillypause.org</a> &middot; <a href="mailto:info@phillypause.org?subject={Uri.EscapeDataString(about.Title)}">info@phillypause.org</a><br>
              Our words are <a href="https://creativecommons.org/licenses/by/4.0/">CC BY 4.0</a>: copy them and pass them on. {Text(about.Updated)}.</p>
            </aside>
            """)
    };
}

// A line of a sign is its words, "||" for the pause bars, or "___" for space to write in.
string Poster(Sign sign, string style)
{
    var lines = string.Concat(sign.Lines.Select(line => line switch
    {
        "||" => "<i class=\"bars\"><b></b><b></b></i>",
        "___" => "<i class=\"write\"></i>",
        _ => $"<span class=\"line\">{Text(line)}</span>"
    }));
    var note = sign.Note is null ? "" : $"<p class=\"note\">{Text(sign.Note)}</p>";
    return $"""<section class="sign {style}"><div class="words">{lines}</div>{note}<div class="foot">{logo}<span>phillypause.org</span></div></section>""";
}

// The same sign over four letter sheets, on white to spare the ink. Each
// left sheet and each top sheet is trimmed on its dashed edge and laid over
// the next one's margin.
string Tiles(Sign sign)
{
    var poster = Poster(sign, sign.Style is "outline" or "blank" ? sign.Style : "home");
    return string.Concat(new[] { "top left", "top right", "bottom left", "bottom right" }.Select((where, i) =>
        $"""<div class="tile t{i}"><div class="window">{poster}</div><p>Sheet {i + 1} of 4, {where}. {Trim(i)}</p></div>"""));

    static string Trim(int sheet) => sheet switch
    {
        0 => "Trim the right and bottom edges on the dashes, lay over sheets 2 and 3, tape behind.",
        1 => "Trim the bottom edge on the dashes and lay over sheet 4.",
        2 => "Trim the right edge on the dashes and lay over sheet 4.",
        _ => "Nothing to trim."
    };
}

// Four to a sheet of card, printed on both sides and cut in quarters.
string Postcards(About about, string message)
{
    var front = $"""<div class="card front"><h1>{string.Join("<br>", about.Title.Split('|').Select(Text))}</h1><p>{Text(about.Lede)}</p><div class="mark">{logo}</div></div>""";
    var back = $"""<div class="card back"><div class="message">{message}</div><div class="address"><span class="stamp">Stamp</span><p>{Text(about.Kicker)}</p><i></i><i></i><i></i></div></div>""";
    return $"""<div class="sheet">{Repeat(front)}</div><div class="sheet">{Repeat(back)}</div>""";

    static string Repeat(string card) => string.Concat(Enumerable.Repeat(card, 4));
}

string Page(string title, string kind, string body) => $$"""
    <!doctype html>
    <html lang="en-US">
    <head>
    <meta charset="utf-8">
    <title>{{Text(title.Replace("|", " "))}} | PhillyPause</title>
    <link rel="stylesheet" href="https://fonts.googleapis.com/css2?family=DM+Sans:ital,wght@0,400;0,700;1,400&family=Oswald:wght@700&display=block">
    <style>{{css}}</style>
    </head>
    <body class="{{kind}}">{{Curl(body)}}
    <script>
    document.fonts.ready.then(() => document.querySelectorAll('.words').forEach(words => {
      // Every line as wide as the sign, then all of them smaller if they stand too tall.
      const lines = [...words.querySelectorAll('.line')], width = words.clientWidth, room = words.clientHeight;
      const gap = room * 0.045, fixed = [...words.querySelectorAll('.bars, .write')].reduce((sum, i) => sum + i.offsetHeight, 0);
      lines.forEach(line => { line.style.fontSize = '100px'; line.style.fontSize = 100 * width / line.offsetWidth + 'px'; });
      const tall = lines.reduce((sum, line) => sum + line.offsetHeight, 0), left = room - fixed - gap * (words.children.length - 1);
      const scale = Math.min(1, left / tall);
      lines.forEach(line => line.style.fontSize = parseFloat(line.style.fontSize) * scale + 'px');
    }));
    </script>
    </body>
    </html>
    """;

async Task<bool> PrintAsync(string input, string output)
{
    var start = new ProcessStartInfo(Chrome()) { RedirectStandardError = true, RedirectStandardOutput = true };
    foreach (var argument in new[]
    {
        "--headless=new", "--disable-gpu", "--no-first-run", "--no-pdf-header-footer", "--virtual-time-budget=15000",
        $"--user-data-dir={Path.Combine(work.FullName, "profile")}", $"--print-to-pdf={output}", new Uri(input).AbsoluteUri
    })
        start.ArgumentList.Add(argument);

    File.Delete(output);
    using var chrome = Process.Start(start)!;
    await Task.WhenAll(chrome.StandardError.ReadToEndAsync(), chrome.StandardOutput.ReadToEndAsync(), chrome.WaitForExitAsync());
    return File.Exists(output);
}

static string Chrome() =>
    new[]
    {
        Environment.GetEnvironmentVariable("CHROME"),
        @"C:\Program Files\Google\Chrome\Application\chrome.exe",
        @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
        "/usr/bin/google-chrome",
        "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome"
    }.FirstOrDefault(File.Exists) ?? throw new FileNotFoundException("Install Chrome, or set CHROME to its path.");

// So whoever edits a guide sees at once that it has run onto another page.
static async Task<int> PagesAsync(string pdf) =>
    Regex.Count(Encoding.Latin1.GetString(await File.ReadAllBytesAsync(pdf)), @"/Type\s*/Page\b");

// Straight quotes in the sources, curled in print. A quote opens after a space
// or an opening mark, and at the start of a block; inline tags don't count.
static string Curl(string html)
{
    var last = ' ';
    return Regex.Replace(html, "<(/?[a-z0-9]+)[^>]*>|&quot;|&#39;|['\"]|&[^;\\s]+;|[^<&'\"]+", match =>
    {
        if (match.Groups[1].Success)
        {
            if (match.Groups[1].Value.TrimStart('/') is not ("a" or "b" or "em" or "strong" or "sup"))
                last = ' ';
            return match.Value;
        }
        var opens = char.IsWhiteSpace(last) || "([/\u201C\u2018".Contains(last);
        var text = match.Value switch
        {
            "&quot;" or "\"" => opens ? "\u201C" : "\u201D",
            "&#39;" or "'" => opens ? "\u2018" : "\u2019",
            var other => other.Replace("...", "\u2026")
        };
        last = text[^1];
        return text;
    }, RegexOptions.IgnoreCase);
}

static string Text(string text) => WebUtility.HtmlEncode(text);

static string StripProlog(string svg) => svg[svg.IndexOf("<svg", StringComparison.Ordinal)..];

internal sealed class About
{
    public string Title { get; set; } = "";
    public string Kicker { get; set; } = "";
    public string Lede { get; set; } = "";
    public string Updated { get; set; } = "";
    public string Layout { get; set; } = "";
}

internal sealed class Sign
{
    public string Name { get; set; } = "";
    public string Title { get; set; } = "";
    public string Style { get; set; } = "";
    public string? Note { get; set; }
    public List<string> Lines { get; set; } = [];
}
