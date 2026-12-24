#:package Markdig
#:package QRCoder
#:package YamlDotNet
#:property TargetFramework=net10.0
#:property PublishAot=false

// Prints the Markdown and HTML files beside this one to PDF, into the site's
// downloads folder, and the Incidents cards from Brand/Incidents: into the same
// folder at their finished size, and beside their source with bleed for a print
// shop. Docs/Outreach/BRAND.md, "Downloads", explains it.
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
// The papers' foot: the same artwork without the empty space around it, as on the card
var mark = logo.Replace("width=\"1254\" height=\"1254\" viewBox=\"0 0 1254 1254\"", "viewBox=\"209 180 841 924\"");
const string star = """ <svg class="star" viewBox="0 0 24 24"><path d="M12 1.2l3.2 7.2 7.8.8-5.9 5.2 1.7 7.7L12 18.1l-6.8 4 1.7-7.7L1 9.2l7.8-.8z"/></svg> """;
var css = await File.ReadAllTextAsync(Path.Combine(source, "print.css"));
var qr = new SvgQRCode(new QRCodeGenerator().CreateQrCode(Site, QRCodeGenerator.ECCLevel.M))
    .GetGraphic(4, "#FFFFFF", "#062F55", drawQuietZones: false, SvgQRCode.SizingMode.ViewBoxAttribute);

var yaml = new DeserializerBuilder().WithNamingConvention(CamelCaseNamingConvention.Instance).Build();
var markdown = new MarkdownPipelineBuilder().UseYamlFrontMatter().UseAdvancedExtensions().Build();

var pages = new List<(string Name, string Html)>();
foreach (var path in Directory.EnumerateFiles(source, "*.md").Order())
    pages.Add((Path.GetFileNameWithoutExtension(path), Document(await File.ReadAllTextAsync(path))));
foreach (var path in Directory.EnumerateFiles(source, "*.html").Order())
    pages.Add((Path.GetFileNameWithoutExtension(path), (await File.ReadAllTextAsync(path)).Replace("{{logo}}", logo)));

var incidents = Path.Combine(root.FullName, "Brand", "Incidents");
var card = new Uri(Path.Combine(incidents, "card.html")).AbsoluteUri;
var cards = new (string Name, string Query, string Folder)[]
{
    ("incidents-card", "?back=list", target),
    ("incidents-card-quotes", "?back=quotes", target),
    ("incidents-list-fedex", "?back=list&bleed=1", incidents),
    ("incidents-quotes-fedex", "?back=quotes&bleed=1", incidents)
};

var work = Directory.CreateTempSubdirectory("phillypause-print-");
try
{
    var jobs = new List<(string Name, string Url, string Folder)>();
    foreach (var (name, html) in pages)
    {
        var input = Path.Combine(work.FullName, name + ".html");
        await File.WriteAllTextAsync(input, html);
        jobs.Add((name, new Uri(input).AbsoluteUri, target));
    }
    jobs.AddRange(cards.Select(c => (c.Name, card + c.Query, c.Folder)));

    foreach (var (name, url, folder) in jobs.Where(job => args.Length == 0 || args.Any(arg => job.Name.Contains(arg, StringComparison.OrdinalIgnoreCase))))
    {
        var output = Path.Combine(folder, name + ".pdf");
        if (!await PrintAsync(url, output))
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

// One sheet for each page: the title bar on the first, a thin one on the rest,
// and the foot on the last. "<!-- page -->" in the Markdown turns the page.
string Document(string text)
{
    var parsed = Markdown.Parse(text, markdown);
    var block = parsed.Descendants<YamlFrontMatterBlock>().First();
    var about = yaml.Deserialize<About>(block.Lines.ToString());
    var parts = parsed.ToHtml(markdown).Split("<!-- page -->");

    return Page(about.Title, string.Concat(parts.Select((part, i) => $"""
        <section class="sheet">
          {(i == 0 ? Top(about) : $"<div class=\"more\"><b>{Text(about.Title)}</b><span>Page {i + 1} of {parts.Length}</span></div>")}
          <main>{part}</main>
          {(i == parts.Length - 1 ? Foot(about) : $"<footer class=\"strip\"><div class=\"mark\">{mark}</div><span>Independent, volunteer-run, Philadelphia's own</span><b>More on the back</b></footer>")}
        </section>
        """)));
}

string Top(About about) => $"""
    <header class="top">
      <p class="kicker">{Text(about.Kicker).Replace(" * ", star)}</p>
      <h1>{Text(about.Title)}</h1>
      <p class="lede">{Text(about.Lede)}</p>
    </header>
    """;

string Foot(About about) => $"""
    <footer class="foot">
      <div class="mark">{mark}</div>
      <p><strong>We're asking for a pause, and for real rules.</strong>
      PhillyPause is an independent, volunteer-run Philadelphia organization. Join us: <a href="{Site}"><b>phillypause.org</b></a><br>
      Questions? <a href="mailto:info@phillypause.org?subject={Uri.EscapeDataString(about.Title)}">info@phillypause.org</a>. Copy this and pass it on: our words are <a href="https://creativecommons.org/licenses/by/4.0/">CC BY 4.0</a>. {Text(about.Updated)}.</p>
      <div>{qr}</div>
    </footer>
    """;

string Page(string title, string body) => $$"""
    <!doctype html>
    <html lang="en-US">
    <head>
    <meta charset="utf-8">
    <title>{{Text(title)}} | PhillyPause</title>
    <style>{{css}}</style>
    </head>
    <body>{{Curl(body)}}
    </body>
    </html>
    """;

async Task<bool> PrintAsync(string url, string output)
{
    var start = new ProcessStartInfo(Chrome()) { RedirectStandardError = true, RedirectStandardOutput = true };
    foreach (var argument in new[]
    {
        "--headless=new", "--disable-gpu", "--no-first-run", "--no-pdf-header-footer", "--virtual-time-budget=15000",
        $"--user-data-dir={Path.Combine(work.FullName, "profile")}", $"--print-to-pdf={output}", url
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
}
