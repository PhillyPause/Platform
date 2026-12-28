# Brand

[`Brand/`](../../Brand/) holds everything made from the PhillyPause mark,
outside the code that serves it.

| Folder | Holds |
|---|---|
| [`Brand/Logo/`](../../Brand/Logo/) | `PhillyPause.svg`, the master: the navy Liberty Bell with its pause bars over the PhillyPause wordmark, cleared to use (PLAN.md §3.1) |
| [`Brand/YouTube/`](../../Brand/YouTube/) | The channel's picture, banner and watermark; [YOUTUBE.md](YOUTUBE.md) says where each goes |
| [`Brand/Print/`](../../Brand/Print/) | The 24 × 36 single-sided poster |
| [`Brand/Downloads/`](../../Brand/Downloads/) | The Sign Ideas infographic and the papers the site hands out ([Downloads](#downloads)) |
| [`Brand/Press/`](../../Brand/Press/) | The press kit and the rally's media advisory ([Press](#press)) |
| [`Brand/Email/`](../../Brand/Email/) | `rally.html`, the picture across the top of the rally's emails and, taller, the press's rally artwork ([below](#the-rallys-email-picture)) |
| [`Brand/Incidents/`](../../Brand/Incidents/) | The Incidents cards, and their files for a print shop ([below](#the-incidents-cards)) |

Two copies of the logo are in use: the site's,
`Website/Website.Portal/wwwroot/phillypause-logo.svg`, and the explainer
video's, `Video/Explainer/production/assets/brand/logo.svg`. Both have to
stay byte for byte the same as `Brand/Logo/PhillyPause.svg`, and a test fails
if either drifts: change the master, then copy it over both. The Incidents
card carries the same artwork, cropped, in `Brand/Incidents/logo.js`, and a
test compares that too.

Every email we send volunteers shows `Website/Website.Portal/wwwroot/img/email-logo.png`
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

### The rally's email picture

`wwwroot/img/email-rally.jpg` is that banner again, at twice the 560 pixels an
email shows it at, because a mail client would drop its layout and Outlook
does not draw WebP. Change `Brand/Email/rally.html`, open it in headless
Chrome at 1120 × 500 and save the screenshot as a JPEG at quality 82. Emails
already sent show the new one too: they link to it rather than carry it, so
keep the file for as long as someone might open one.

## Downloads

The front page's Downloads dialog, also at `phillypause.org/downloads`, is a
short list of PDFs. A title, or the arrow at the end of its row, downloads the
file; the eye beside the arrow opens it in a new tab.
`Website/Website.Portal/Downloads.cs` holds the list in groups; a group can
have an end date, and the rally's own comes down when the rally ends, along
with its note at the foot of the dialog. One thing can carry a flag, for what
nobody should miss: the Rally Day Guide's "Must read!". A test fails if a file
is listed and missing, or there and not listed. To replace a file, keep its
name, so links people have passed on still work.

What goes in it:

- **Only what does real good.** A short list gets read. Something new has to
  earn its place, and may take another's.
- **No signs to print.** A handmade sign does far more than a printed one, so
  there is one infographic, Sign Ideas, to get people making their own.
- **One PDF of each thing, in color.** Any printer makes its own grayscale.
- **No file type or size in the list.** They are all small PDFs.
- **One line to a title,** on a phone too: 33 characters at most, or a test
  fails. A long title is cut short in the list, never on the paper.

The flyers are drawn elsewhere and kept only as PDFs. A new copy of one needs
two things checked: a curly apostrophe in "before it's too late!", and a title
like "Flyer: Protect Our Kids | PhillyPause", which a browser's tab shows.
Everything else is
written in `Brand/Downloads/`, and printed from there through Chrome:

| Source | Prints |
|---|---|
| `sign-ideas.html` | The Sign Ideas infographic, one page. The signs are a list in its script, and drawn from it |
| `*.md` | One PDF for each, with its name |
| `../Incidents/card.html` | The two Incidents cards: one front, with 52 incidents or 12 quotes on the back |
| `print.css` | How the Markdown ones look: the flyers' colors, Oswald and DM Sans, the Incidents card's title bar and foot |

```
dotnet run Brand/Downloads/build.cs             # everything, under half a minute
dotnet run Brand/Downloads/build.cs sign brief  # only names containing these words
```

It writes into `Website/Website.Portal/wwwroot/downloads`; commit the PDFs
with the source. It prints how many pages each one takes. Everything here fits
one, except the position paper and the politician briefing, which fill both
sides of a sheet. If a count goes up, something has run over: cut words, or
move `<!-- page -->`, which is where a paper turns the page. In these files:

- **They read as one set.** A paper has one name, in title case: its own title,
  the list (which may cut it short) and any other paper that names it. Our ask is in
  the same words in all of them, and in the site's own
  ([the-ask.md](../../Website/Website.Content/Content/act/learn/the-ask.md)).
  When one changes, or comes off the list, read the others.
- Every figure has a footnote naming its source. The same figure can be in more
  than one of them: change it in each. Anything about the Hugging Face incident
  has to be in [INCIDENT_FACTS.md](../INCIDENT_FACTS.md).
- `updated:` is the month its facts were last checked, printed at the foot.
- In `kicker:`, ` * ` prints as the flyers' star.
- **The politician briefing goes stale fastest.** Its lede has the day it was
  checked. Before a batch is printed, open its sources again and look for new
  votes and statements. A stand is what someone said or did, never a guess, and
  goes in with a source; data centers are marked as the separate question they
  are. `{.for}`, `{.rules}`, `{.against}` or `{.none}` after a stand draws its
  square.
- Spelling is American, as on the flyers.
- Sign Ideas keeps its own advice: seven words or fewer to a sign, and no
  wooden or metal poles. It carries no date, so it outlasts any one rally.

## Press

The menu's Press opens a dialog, also at `phillypause.org/press`: how to reach
us, the papers, the logos and artwork, and what a reporter needs to get us
right. `Website/Website.Portal/Press.cs` lists the files, and holds the
paragraph about us to copy and the address and number reporters use; a test
keeps those the same on the papers. `PressRoom.razor` has the rest of the
words. The advisory, the rally's artwork and its paragraph come down when the
rally ends.

The same command makes everything in `Website/Website.Portal/wwwroot/press`,
and a test fails if a file there is not offered, or offered and not there:

| Source | Makes |
|---|---|
| `Brand/Press/press-kit.md` | `press-kit.pdf`, both sides of a sheet |
| `Brand/Press/media-advisory.md` | `media-advisory.pdf`, one page: who, what, when, where and why |
| `Brand/Logo/PhillyPause.svg` | The logo in navy and in white, as SVG and as PNG on a clear background, without the empty space around the master |
| `Brand/Email/rally.html` | `regulate-ai-now.jpg`, the rally's artwork at 2240 × 1260 |

The rules for the papers above hold for these, and three more:

- **A reporter will check it.** Say nothing about the July break-in that METR's
  report does not say, and keep what limits the story in with it.
- **Quote PhillyPause, not a person,** unless that person has said the words
  and agreed to their use. The kit's lines come from the position paper, so
  change them there first.
- **Nobody's photo, phone number or private address** goes in without their yes.
  The repository is public: pushing it publishes it.

For another event, write a new advisory, and list it in `Press.cs` with its end.

### The Incidents cards

A two-sided card to hand out, 5.5 by 8.5 inches on card stock. The front is
drawn in `card.html`; the backs are lists in `incidents.js` and `quotes.js`,
where `spare: true` keeps a line off the card, ready to swap in.

- [INCIDENTS.md](INCIDENTS.md) has the source of every line. Nothing goes on
  without one that somebody has opened and read, and the wording is never
  stronger than it: "Lawsuit:", "Prosecutors:" and "in a test" stay.
- The backs are full. Look at the printed page after a change: a line that no
  longer fits runs off the side without a warning.
- `build.cs incidents` prints four files: the two in the Downloads list, and
  `incidents-list-fedex.pdf` and `incidents-quotes-fedex.pdf` beside the source,
  with an eighth of an inch of bleed, for a print shop. At FedEx Office, order
  them as double-sided 5.5 by 8.5 postcards: it prints ordinary documents with a
  white margin.
- The fonts are fixed-weight files on purpose. Chrome puts variable ones into a
  PDF in a form print shops can refuse.

The retired logo, PauseAI US's mark with a Liberty Bell flag, never goes
in `Brand/` or anywhere else in the repo (CLAUDE.md).
