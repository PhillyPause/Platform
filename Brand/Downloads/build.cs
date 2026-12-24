#:package Markdig
#:package QRCoder
#:package YamlDotNet
#:property TargetFramework=net10.0
#:property PublishAot=false

// Prints the Markdown and HTML files beside this one to PDF, into the site's
// downloads folder. Docs/Outreach/BRAND.md, "Downloads", explains it.
//
//   dotnet run Brand/Downloads/build.cs             everything
//   dotnet run Brand/Downloads/build.cs sign brief  only names containing these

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
foreach (var path in Directory.EnumerateFiles(source, "*.md").Order())
    pages.Add((Path.GetFileNameWithoutExtension(path), Document(await File.ReadAllTextAsync(path))));
foreach (var path in Directory.EnumerateFiles(source, "*.html").Order())
    pages.Add((Path.GetFileNameWithoutExtension(path), (await File.ReadAllTextAsync(path)).Replace("{{logo}}", logo)));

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

    return Page(about.Title, $"doc {about.Layout}", $"""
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
        """);
}

string Page(string title, string kind, string body) => $$"""
    <!doctype html>
    <html lang="en-US">
    <head>
    <meta charset="utf-8">
    <title>{{Text(title)}} | PhillyPause</title>
    <link rel="stylesheet" href="https://fonts.googleapis.com/css2?family=DM+Sans:ital,wght@0,400;0,700;1,400&family=Oswald:wght@700&display=block">
    <style>{{css}}</style>
    </head>
    <body class="{{kind}}">{{Curl(body)}}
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
