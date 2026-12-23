# Brand

[`Brand/`](../../Brand/) holds everything made from the PhillyPause mark,
outside the code that serves it.

| Folder | Holds |
|---|---|
| [`Brand/Logo/`](../../Brand/Logo/) | `PhillyPause.svg`, the master: the navy Liberty Bell with its pause bars over the PhillyPause wordmark, cleared to use (PLAN.md §3.1) |
| [`Brand/YouTube/`](../../Brand/YouTube/) | The channel's picture, banner and watermark; [YOUTUBE.md](YOUTUBE.md) says where each goes |
| [`Brand/Print/`](../../Brand/Print/) | The 24 × 36 single-sided poster |
| [`Brand/Downloads/`](../../Brand/Downloads/) | The words and layout of the signs, guides and papers the site hands out ([Downloads](#downloads)) |

Two copies of the logo are in use: the site's,
`Website/Website.Portal/wwwroot/phillypause-logo.svg`, and the explainer
video's, `Video/Explainer/production/assets/brand/logo.svg`. Both have to
stay byte for byte the same as `Brand/Logo/PhillyPause.svg`, and a test fails
if either drifts: change the master, then copy it over both.

The joining emails show `Website/Website.Portal/wwwroot/img/email-logo.png`
instead, because mail clients do not draw SVG. It is a rendering, not a copy:
the master drawn at full size on white by headless Chrome, trimmed to the
artwork and scaled to 280 pixels wide, twice the width the email shows it
at. Change the master, and make it again the same way.

The rally banner's picture, `wwwroot/img/rally.webp`, is the people from the
"Regulate AI Now!!" flyer on a clear background (the sun behind them is CSS).
It is wider than the flyer's: the flyer cuts off the outer two at the
shoulder, and the banner's copy draws the rest of the leather jacket and the
pale shirt in the same three inks. The banner's amber `#FFA72D`, navy
`#062F55` and cream `#FFF8E9` are the flyer's own, as are Oswald and
Montserrat. `Rally.cs` holds its name and times; it comes down by itself when
it ends.

## Downloads

The front page's Downloads dialog, also at `phillypause.org/downloads`, hands
out signs, flyers, guides and papers as PDFs. It shows titles only, so a title
has to say what the thing is. `Website/Website.Portal/Downloads.cs` lists them
in groups; a group can have an end date, and the rally's own comes down when
the rally ends. A test fails if a file is listed and missing, or there and not
listed. To replace a file, keep its name, so links people have passed on still
work.

The flyers are drawn elsewhere and kept only as PDFs. Everything else is
written in `Brand/Downloads/` and printed from there, through Chrome:

| Source | Prints |
|---|---|
| `signs.yml` | Every sign twice: a poster of 18 × 24 inches, and four letter sheets to tape together at home |
| `rally/`, `guides/`, `papers/`, `facts/`, `officials/` | One PDF for each Markdown file, with its name |
| `print.css` | How all of it looks: the flyers' colours, Oswald and DM Sans |

```
dotnet run Brand/Downloads/build.cs            # everything, about half a minute
dotnet run Brand/Downloads/build.cs jobs kids  # only names containing these words
```

It writes into `Website/Website.Portal/wwwroot/downloads`; commit the PDFs
with the source. It prints how many pages each one takes: a guide on
`layout: tight` is meant to fit one. In these files:

- Every figure has a footnote naming its source, and the fact sheet repeats the
  main ones: change a figure there too. Anything about the Hugging Face incident has
  to be in [INCIDENT_FACTS.md](../INCIDENT_FACTS.md).
- `updated:` is the month its facts were last checked, printed at the foot.
- Spelling is American, as on the flyers.
- Signs carry no date, so they outlast any one rally.

The retired logo, PauseAI US's mark with a Liberty Bell flag, never goes
in `Brand/` or anywhere else in the repo (CLAUDE.md).
