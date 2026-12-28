# ManyHands

PhillyPause's volunteer system: what needs doing, who said they would do it,
and the people outside PhillyPause we are working on. It lives in this
solution beside the website, is served by the same host, and is **off unless
`ManyHands:Enabled` is set**.

It serves **one organisation, PhillyPause, and nothing else**. It began as a
multi-chapter platform for PauseAI US in its own repo
(`PhillyPause/ManyHands`, now archived). What came across is the subset
PhillyPause uses, with every trace of the multi-chapter design taken out.
Simplicity is the point: nothing here exists to serve a second organisation.

## 1. What it does

| Area | What a person can do |
|---|---|
| Activities | Browse what is coming up without an account; filter by type |
| Signup | Sign up with a name, an email and the kinds of thing they like doing; capacity and a waitlist, and a freed place goes to the next person in line |
| Sign-in | Passwordless: one email with a link and a six-digit code, either of which signs in once |
| Joining | Name, email and interests; then one email asking them to confirm the address is theirs, with a link that removes them just as easily (Joining, below) |
| Mail | Confirmation, a reminder the day before, "you are in" off the waitlist, a welcome, one-click unsubscribe |
| Self-service | See and cancel their signups, change interests, export everything held about them, delete themselves |
| Calendar | An ICS feed of activities, and a private one of their own signups |
| Organizing | Create, edit and publish activities; the roster; QR check-in at the door; invite people by email; change who is an organizer; export participation |
| CRM | Organizations, contacts, a timeline of interactions, an engagement pipeline, tasks |
| Outreach email | Compose, send, and receive replies inside ManyHands, threaded; whoever wrote is told of an answer or a bounce; unrecognised mail is kept for triage |
| Partners | Groups we ask for help: whose each one is, how we get on with them, what we have asked and what comes next; a letter to each to start from, whose sending and answer move the ask; an ask nobody answers closing by itself; an email each Monday of what is due; a board per event; each one's tracking link and what it has brought; who knows whom; the list out as a file |
| Officials | The members of Congress, refreshed weekly from a public dataset, importable into the CRM |
| Outreach | A log of members and visitors contacting their officials from the action centre (`/act`): their own record, and the organizers' view of who is reaching whom |
| Discord | Announce on publish, a thread per activity, a DM on signup, slash commands, interest pings, role sync |

Not here, and not coming back: multiple chapters or a "national" tier,
row-level security, Luma publishing, web push, logged hours, the Blazor WASM
client and its HTTP API, Aspire, and a separate worker process.

What is built so far is in [section 7](#7-status).

## 2. Rules — settled, do not relitigate

- **One organisation.** No chapter, tenant or national concept anywhere: not a
  table, a column, a parameter or a word in the UI. `SchemaTests` fails if a
  tenant column or a row-level-security policy appears.
- **Activities, not shifts.** Volunteers state *interests* (activity types)
  and sign up for *activities*, which carry their own time, place and
  capacity. "Shift" and "opportunity" appear nowhere: not in the schema, the
  code or the copy.
- **Interests, not hours.** Participation is derived from signups and
  check-ins. There is no timesheet.
- **All outreach mail lives inside ManyHands**, inbound and outbound. Nobody's
  personal inbox is the system of record.
- **Static server rendering, but for the organizers' app.** The pages are
  server-rendered Razor components and `EditForm`s, like the rest of the
  site. The exception is the organizers' app (`TeamApp`): the team pages on
  its list run interactive on the server, on Syncfusion's grid. Either way
  they call the data layer directly; there is no HTTP API and no WASM.
- **The site never needs ManyHands.** Off, nothing of it is registered and the
  site needs no database. On, the home page still never touches the
  database: its content is hand-edited and the account bar reads only the
  sign-in cookie, so an outage cannot take the front page down.
- **Every message leaves through the outbox**, queued in the same transaction
  as the write that caused it. Delivery is at least once, so every handler
  must survive running twice. Renaming an outbox `kind` means migrating the
  stored rows too, or reminders re-send.
- **Signup capacity is serialised with `pg_advisory_xact_lock`** on the
  activity, taken by both signup and cancellation, so two people cannot take
  the last place and a freed place goes to exactly one person.
- **Secrets are never stored readable.** Sign-in and invite links are kept as
  hashes. Volunteers' own mail (`email_messages`) is shown on no page.
- **Seed data is fictional and opt-in**: a script whose name contains
  `_seed_` runs only when `ManyHands:Seed` is true, which nothing sets in
  production, and set outside Development it stops the site starting.
  `example.test` addresses and `555-01xx` numbers, never real people, and
  no activities.

## 3. Shape

| Project | Holds |
|---|---|
| `ManyHands.Core` | Records, enums and results. No framework, no packages |
| `ManyHands.Data` | Dapper repositories, the DbUp migrations, mail, Discord, the federal dataset, the background workers |
| `ManyHands.Tests` | xunit, against real Postgres in a container |
| `Website.Portal` | The pages, under its own components, and the few endpoints a page cannot be: one-click unsubscribe, the ICS feeds, the team's files |

`Website/Website.Portal/Program.cs` calls `AddManyHands()` and `MigrateManyHands()`
only when the flag is on. The background workers are hosted services in the
same process: there is one instance, so there is nothing to coordinate. With
the flag off, `UseManyHandsGate` answers every `/volunteer`, `/events` and `/team` path
with the ordinary 404, so no page reaches for a service that was never
registered.

### The volunteer pages

Static SSR Razor components in `Website/Website.Portal/Components/Volunteer`, on
`VolunteerLayout`: the front page's paper, the account bar, the masthead and
nav band made small (`PaperMast`: Front page, Events, My page, My outreach,
Team for organizers, and Join or Act), and the same parts as the team pages
(`manyhands.css`, below). A member never leaves the front page's look for
their own pages. Helpers that are not components live in
`Website/Website.Portal/Volunteer`.

| Route | Page |
|---|---|
| `/events` | Not a page here: the front page's Events dialog (`EventsList`), what is coming up, filterable by type, with the public calendar feed. Its filters link back to `/events?type=...` |
| `/events/{slug}` | One activity and its signup form, at its readable address (`/events/philly-says-pause`). The slug comes from the title, gets the date added when the title's is taken, follows the title while a draft (or takes one an organizer types in the editor), and is frozen from the first publish, since emails and posters carry it. The database keeps the rule (`0004_activity_slugs.sql`); `ActivitySlug.From` mirrors it so the editor can show the address |
| `/volunteer/activity/{id}` | Where activities lived before slugs. It answers with a permanent redirect to `/events/{slug}`, keeping `?src=`, because emails and Discord posts already sent carry it. A draft or unknown id is a 404 |
| `/join` | Joining is not a page here: it is the front page's Join us dialog (On the site, below). Every Join link goes to it |
| `/volunteer/sign-in` | Not a page here: the front page with the Sign in dialog (`SignInDialog`), as `/join` is with Join, and where any page that needs a sign-in sends the reader, with `?ReturnUrl=`. It emails a link and a six-digit code, then asks for the code. The code is for a site installed to a phone's home screen, which keeps its own cookies, so the link would sign in the browser instead; a right code goes back to `ReturnUrl`, only ever within the site |
| `/volunteer/sign-in/{token}` | The front page with a second dialog (`SignInLinkDialog`): opening the link shows a button, and **pressing it** spends the token and lands on the front page |
| `/volunteer/me` | A summary at the top (coming up, done, what they like, how news reaches them), then a section each, listed at the side: My signups (coming up, with cancelling, and done), What I like doing, Email and notifications (one form with the interests, so either Save saves both), Discord unlink, Calendar feed, My data (export, delete). Sign out and Events head the page |
| `/volunteer/check-email` | The front page with the Check your email dialog, where joining redirects someone not yet confirmed: what the email looks like, and what to do if it does not come. `?again=true` when it was sent again |
| `/volunteer/confirm/{token}` | Not a page here: the front page with the Finish joining dialog, where the link in a joining email lands. It greets them by name; **pressing** "Yes, that's me" confirms the address and signs them in, and "That's not me" is a link to removal |
| `/volunteer/welcome` | The front page with the Welcome dialog, where confirming redirects: what happens now, ACT, a friend to bring, the primer, back to the front page. It does not link to their page yet |
| `/volunteer/remove/{key}` | The front page with the Leave the list dialog: "Not you, or changed your mind?" Asks, then deletes them, as the button on their page does, and signs this device out if it was them. Never an organizer |
| `/volunteer/unsubscribe/{key}` | Asks, then unsubscribes |
| `/volunteer/link-discord/{token}` | Where `/link` in Discord sends someone: signed in, one press links the account |
| `/volunteer/outreach` | The officials they have called and written to from `/act`, how it went, and who is worth a follow-up call |

Endpoints that are not pages: `/volunteer/calendar.ics`,
`/events/{slug}/calendar.ics` (one activity, for "Add it to your calendar" in
its emails), `/volunteer/calendar/{key}.ics`, `/volunteer/me/export.json`, and
`/volunteer/unsubscribe/{key}/one-click`, which a mail client's own
unsubscribe button posts to with no token (RFC 8058). The site's own
`/rss.xml` and `/sitemap.xml` (`Website.Portal/Feeds`) carry the published
activities still to come, newest published first in the feed; with
ManyHands off the feed is empty and the sitemap lists the other pages.

Three things about signing in:

- **A link is spent by a press, not a visit.** Mail scanners open every link
  in a message to check it; a link spent on arrival would be spent by the
  scanner. The unsubscribe link in an email body asks first for the same
  reason.
- **The cookie names the person; the database says what they may do.** It
  carries the volunteer id, plus a name and role for the account bar to show,
  so no page waits on the database to say who is signed in. Access never reads
  those: every team page reads the role fresh, so a removed organizer stops
  being one at once. The name and role in the cookie are re-checked against
  the database every five minutes, and a deleted volunteer is signed out.
- **A signed-in page is never cached** (`Cache-Control: no-store, private`):
  it carries the reader's name, and a copy would greet the next reader as them.
- **The keys that sign the cookie live in Postgres** (`data_protection_keys`).
  In the container they would be replaced by every deploy, signing everyone
  out on each merge to `main`.

### Joining

Anyone can type any address into the Join form, so joining asks the
person to confirm the address is theirs before ManyHands counts them as a
member who hears about new activities. It asks gently. These are volunteers,
and doing nothing is a fine answer.

- **One email, then one reminder, then silence.** Joining queues
  `member.confirm` at once and `member.nudge` to wait three days
  (`VolunteerRepository.NudgeAfter`). The reminder says it is the last and
  sends nothing to anyone who has confirmed, removed themselves or
  unsubscribed by then. Joining again before confirming sends the email
  again, never a second reminder.
- **The click is the point of a joining email**, so it is one big "Confirm my
  email" button, with the link written out below it.
- **Every joining email carries a removal link** as plainly as the confirm
  link: `/volunteer/remove/{key}` deletes the person outright, with no
  sign-in, because someone else may have typed the address.
- **The confirm link lasts 30 days**, or until any one of them is pressed,
  which spends them all. A month-old email cannot sign anyone in. Pressing
  one signs the person in, since it proves they read mail there.
- **Unconfirmed is not unwelcome.** They are on `/team/members`, marked "not
  confirmed yet", and can sign up for activities as anyone can, with the
  mail that goes with that. What they do not get is interest pings: those
  wait for a confirmed address. Signing in confirms too, and so does
  accepting an invite, which was mailed to that address.
- **An activity signup from a new address offers it once**: the signup's
  own confirmation email carries the confirm link, with no reminder after.
- **Nobody is removed for not answering.** An unconfirmed person stays until
  they remove themselves.

`volunteers.email_verified_at` is the state: set, the address is confirmed.

### The emails

Every email to a volunteer goes out two ways at once, as HTML and as plain
text, and the reader's mail client shows whichever it can. Only outreach mail
(The team pages, below) is text alone: one person is writing to another.

- **Both are made from the same parts.** `EmailTemplates` says what each email
  says, `EmailParts` turns each piece into both forms, and a test holds that
  everything the HTML links, the text links too. `email_messages` records the
  text.
- **One look:** the logo, a greeting, the activity with its day on a calendar
  leaf and a link that adds it to the reader's own, one thing to press, and
  the way out in small print. Tables and inline styles only, and PNG or JPEG
  pictures, because mail clients draw little else (BRAND.md).
- **Names are greeted in their proper case.** `PersonName.Proper` turns "maya
  okafor" and "MAYA OKAFOR" into "Maya Okafor", and leaves alone a word its
  owner put in mixed case. It changes only what is shown: the database keeps
  what they typed.
- **An activity can bring a picture and something to read first**, by slug, in
  `EmailOptions.Features`. The rally's are set in `Rally.cs`.

### Send to a friend

Someone who has just signed up or joined gets a "Send to a friend" button, on
the page and again in the confirmation, the reminder and the welcome. It opens
an email in their own mail app, already written (`FriendInvite`), with the
address left for them; "Copy the message" is for whoever would rather text it.
**Nothing is sent from here**: a friend hears from someone they know, nobody
can use our address to write to a stranger, and we hold no address its owner
did not give us. Its link carries `?src=friend`, so "Came via" shows who came
that way. Someone on a waitlist is not asked.

### Tracking codes

Every link we hand out can carry a code saying who handed it out:
`phillypause.org/?src=newsguild` for a partner, `?src=rally-flyer` for a
poster. `TrackingCode` decides what counts: lower-case letters, digits and
dashes, at most 40. Anything else is ignored, never refused, so a mangled link
still lets someone join.

- **The code rides on the address, not in a cookie.** The Join us form posts
  to `/join?src=…`, and the Events dialog adds it to each activity's link, so
  the activity page's signup carries it too. The privacy page's one cookie
  stays one.
- **The first link counts.** `volunteers.source` is written when the row is
  created and never after: joining again, or signing up later through another
  partner's link, does not move someone. Each signup also keeps the code it
  came with, in `signups.referral`; `signups.source` is the channel (web,
  Discord, organizer) and means something else.
- **Organizers see it** as "Came via" on `/team/members` and in its file, and
  the person sees it in their own download. Deleting someone leaves the code,
  as it leaves their signups: a partner who brought twelve people still
  brought twelve.

### The team pages

Under `/team`, in `Website/Website.Portal/Components/Team`, all behind
`TeamPolicies.Organizer`. A member who wanders onto one gets the ordinary 404:
there is nothing there for them. The role is read from the database on every
request.

- **One frame, static or in the app.** Every team page sits in `TeamShell`:
  an app bar (who is signed in, My page, Sign out) and a sidebar grouped
  Volunteering, Lobbying, Mail and Site, with the page's place marked, a
  record's own page under the place it belongs to. `TeamAppLayout` (the
  app's pages) and `TeamLayout` (the rest) both wrap it, and neither sits
  under the public site's header. It is plain markup, so a static page
  downloads nothing for it; on a phone the sidebar is a menu opened by a
  hidden checkbox and CSS, as the front page opens its dialogs. A link
  between the app and a static page loads the page in full.
- **The sidebar is one list**, `TeamNav`: a place added to its section there
  is on every team page. `SiteLinks` is where a public area joins.
- **One look, both sides.** `manyhands.css` holds the parts the team pages
  and a member's pages share: a page header (title, a line saying what is
  here, the main actions), panels, tables that become cards on a phone,
  badges that say a state in a word, primary, secondary and danger buttons,
  labelled fields with help, and empty states that say what to do next.
  Light only, in the front page's ink, cream and red, checked for contrast in
  its header. Panels and fields are the front page's paper, ruled off in its
  rule colour rather than lifted off it in white. `team-app.css` gives
  Syncfusion's grid and dialogs the same look, on the app's pages only.

| Route | Page | Who |
|---|---|---|
| `/team` | At a glance: what is next and how full, who joined this week, who has not confirmed, open and overdue CRM tasks, mail waiting to be identified (`ReportingRepository.GetOverviewAsync`, counts only). Then every activity, drafts included, with the numbers; the participation CSV | Organizers |
| `/team/activity/new`, `/team/activity/{id}/edit` | The editor. Times are typed in Philadelphia's clock and stored as instants | Organizers |
| `/team/activity/{id}` | Publish or unpublish; the roster, one big button per name for check-in; walk-ins | Organizers |
| `/team/activity/{id}/check-in` | The QR code for the door | Organizers |
| `/team/members` | Everyone, newest first, one line each, as a grid: a filter row that narrows the list as you type, sorting, a page at a time. Email, the day they joined (MM/dd/yyyy, Philadelphia's clock), which tracking code brought them ("Came via"), whether they have confirmed, their role, and what they like doing as two-letter codes with the full name on hover (`InterestCodes`). Icon buttons send the joining email again, change a role and delete. "Download the list" is `/team/members.csv`: the same people and columns, newest first, the interests written out | Organizers see, download and resend; admins change and delete |
| `/team/invites` | The join link, invitations by email, and their state | Organizers |

Two public pages come with them: `/volunteer/join/{token}`, where an
invitation lands (accepting signs the person in, since it proves they read
mail at that address), and `/volunteer/check-in/{token}`, where the door code
leads.

- **Publishing is the announcement.** It queues `activity.published`, which
  emails everyone whose interests match the activity's types, once each,
  however often the row is delivered. Publishing something already published
  queues nothing; unpublishing is silent.
- **The door code** is the activity and an expiry sealed by Data Protection's
  time-limited protector, valid for twelve hours. Its keys are the ones in
  Postgres, so it needs no secret of its own and survives a restart.
- **What the members page does, `MemberAdminRepository` checks again**,
  reading the role of whoever pressed from the database, whatever the page
  offered. Changing a role is admins' alone, and the last admin cannot stop
  being one. Deleting is admins' alone, is the same anonymising deletion as
  a person's own button, asks first, and never takes an admin or the person
  pressing. Sending the joining email again queues `member.confirm` as
  joining again would, never to someone confirmed or unsubscribed, and not
  twice in fifteen minutes.
- **A walk-in** is confirmed and checked in on the spot, past capacity if need
  be, with or without an email.
- **Both CSVs defuse formulas.** Names in them were typed into
  public forms, so a cell starting with `=`, `+`, `-` or `@` gets a leading
  apostrophe before a spreadsheet can run it.

### The CRM and the inbox

Also under `/team`, also for organizers: `Components/Team/Crm` and
`Components/Team/Inbox`.

| Route | Page |
|---|---|
| `/team/crm` | Organizations, filterable by kind; every open task; adding one |
| `/team/crm/organization/{id}` | People, engagements, tasks, the timeline and its mail; details |
| `/team/crm/pipeline` | Every engagement as a card in its column, moved with arrows |
| `/team/crm/engagement/{id}` | Tasks, the timeline, and details: status, category, owner, when. A partner's ask opens on the partner's page instead |
| `/team/crm/officials` | Members of Congress for PA and its neighbours; import one as an organization |
| `/team/outreach` | Calls and messages from the action centre: this week and month, by official, the most active members, federal offices nobody has reached, the latest; the log as a CSV |
| `/team/inbox` | Every outreach thread, and the ones from senders nobody has identified |
| `/team/inbox/{conversation}` | A thread, a reply, and "who is this?" for a stranger |
| `/team/inbox/new`, `/team/inbox/templates` | Writing, from a template if one fits. A partner's person opens the partner's letter instead. The templates page also has the Outreach Kit's posts for Reddit, to copy |

- **Removing is hiding.** Organizations, contacts, engagements and tasks are
  soft-deleted; interactions never are. A staffer who left still explains a
  conversation from last March.
- **What was said to a contact shows on their organization**, and every email
  sent or received with a known contact is logged on the timeline too, so
  "what have we said to this office" is one page.
- **Importing an official is idempotent**: the office's bioguide id is its
  `external_ref`, so importing it twice finds the same organization.
- **Outreach goes from `Email:OutreachAddress`** with our own Message-ID, and
  a reply carries In-Reply-To and References, so threads hold in both
  directions. It shows the writer's name, "Maya Okafor at PhillyPause". The
  form names the message (`SendId`), so pressing Send twice sends once.
- **Whoever wrote is told by email** when an answer comes or a message
  bounces, with a button to the thread; failing them, the partner's owner. An
  answer nobody is dealing with waits in the inbox.
- **The outreach log keeps that it happened, never what was said.** "I
  called" and "I sent it" on the action centre's pages (`LogAction`) record
  the official (by the directory's key and their name at the time), the
  channel, how a call went, and an optional note of at most 500 characters.
  Signed in, it is the member's; not signed in, it is nobody's and still
  counted. It is in the member's export, and deleting them clears their
  notes and keeps the count, as signups do. The CSV defuses formulas like
  the participation file.

### Partner outreach

The Outreach Kit's way of growing the list: ask organisations whose members
already care about AI to share PhillyPause with them, and build on whoever
says yes. Two things are kept apart, so an event ending closes what was asked
for it and leaves the relationship where it was:

- **A partner** is a CRM organization with a stage (`PartnerStage`: New, In
  touch, Helping, Partner, Not now) and an owner, the organizer who looks
  after them. Offices and venues have no stage and are untouched by any of
  this.
- **An ask** is one thing asked of one partner, for one event or for none: a
  CRM engagement with a rung of the ask ladder on it (`PartnerAsk`), so the
  timeline, tasks and mail work for it as for any other. It stands at To ask,
  Asked, Talking, Said yes or Done, or ends at Said no or No reply. Asks are
  on the partners' board; the pipeline shows every other engagement.

| Route | Page |
|---|---|
| `/team/partners/board` | One event's asks, a column for each place an ask can stand; the rally's until it is over, then the next event's, or `?event=` a slug. A partner not asked yet is a card under To ask, the A list first and B and C folded. Everyone's, mine or nobody's. The heading counts who was asked, who said yes, and who signed up through a partner's link (`signups.referral`). A card's buttons record what needs no explaining |
| `/team/partners/{id}` | One partner: the next step, the form that records what happened, everything asked of them, people, tasks, the timeline, who they know, and their tracking link with a QR code for flyers and who joined through it. The same page as `/team/crm/organization/{id}`, which sends a partner's visitors here |
| `/team/partners/{id}/write` | Writing to them: the letter for the ask, filled in, with what we know about them beside it. `?ask=` an ask there already is; or `?rung=` and `?event=` for a new one; `?to=` a person |
| `/team/partners` | Every partner as a grid (in the organizers' app): priority, stage, owner, how many people its link brought and how many confirmed, the last touch, and the next step. Above it, confirmed members against the goal of 1,000, split into partners' links, other links and no code. "Download the list" is `/team/partners.csv` |

- **The next step is worked out, never typed** (`PartnerRules`): find who to
  write to, make the ask, follow up on a day, answer them, or stop.
- **Recording what happened is what moves things.** "I sent it", "They
  replied" and the rest put an entry on the timeline and move the ask, all or
  nothing. The stage moves forward by itself, up to Helping; Partner and Not
  now are set by a person. Whoever first writes to a partner nobody has
  becomes their owner.
- **The letters are the kit's** (`PartnerLetters`): an opening for each kind
  of group, the one request the ask makes, and the single follow-up. The
  names, the event and the partner's link are filled in. What only the writer
  can say stays in [square brackets], and a letter with any left neither sends
  nor copies.
- **There are two ways out.** With an address on file it is sent from the
  page. Otherwise it is copied, their site opens, and "I sent it" records it.
- **Mail moves the ask as recording it by hand would.** Sending is the first
  message or the follow-up, and is refused where the rules refuse it. An
  answer makes it Talking, unless they had said no; an out-of-office note
  moves nothing. A first message that bounces goes back to To ask.
- **Deleting an organizer** leaves their partners with nobody, who then show
  under Nobody's yet.
- **An ask nobody answers closes by itself** (`PartnerWorker`, every five
  minutes): a week after its follow-up, or the day after its event, whichever
  comes first (`PartnerRules.ClosesOn`). It goes on the timeline, the stage
  stays where it was, and an answer that comes later opens it again. A
  follow-up that would fall on or after the event's day is never asked for.
- **Every organizer gets an email on Monday at nine**, Philadelphia's time:
  what their own partners need that week, what is due for partners nobody
  looks after, how the event is going, and what closed with no reply. The
  event is one the site leads with (`EmailOptions.Features`) or that partners
  have been asked about, so ordinary tabling brings no email. With nothing to
  say nothing is sent. A site that was down at nine sends it until noon, and
  not after.

Settled, from the kit:

- **We never import anyone's list.** Partners share our link; people join
  themselves and confirm their own address. Nothing here holds a partner's
  members.
- **One email at a time, written for that organisation, one ask in it.**
  There is no bulk send.
- **Follow up once, seven days after asking, then stop.** The next step says
  when, a second follow-up is refused, and seven days after the first the site
  closes the ask as No reply by itself. Once they have answered it is a
  conversation, and the rule is only whose turn it is.
- **Work the list A first.** A: AI-risk groups that already agree. B: unions,
  creatives, libraries and parents with an AI fight of their own. C: broader
  civic, tech and media.
- **The ask ladder, one rung at a time:** share our link; let us table; a
  speaker slot; co-host an event; a shared action.
- **PauseAI US is never contacted** (CLAUDE.md). `NeverContact` refuses it in
  the import, on its organization page, in what is saved, and as the address
  of any outreach mail; a test holds it.

**There is no import page.** A list of partners comes in rarely, so Claude
loads it, and only when asked: `PartnerRepository.ImportAsync` takes the rows
as tab-separated or CSV text (Organization, Priority, Status, Category,
Contact channel, Why they fit, Link, Found via, Tracking code, Notes) and the
links between organisations (From, Connection, To, Source). Try it on a
throwaway database first. The live one answers only the app (HOSTING.md), so
reaching it takes the user's yes.

It is safe to run again. It finds an organization by name, ignoring case (and,
for a link's end, what is in brackets), and fills only what is blank on one
that exists, so nothing an organizer has set is overwritten by an old copy. A tracking code
another organization holds is left off, and the report says so. A link whose
ends are neither of them an organization here is left out; one end that is
not (a hearing, a coalition) is kept by name. An email address in the Contact
channel becomes someone to write to.

#### Receiving replies

With `Email:InboundApiKey` set, `InboxWorker` asks Resend once a minute for
mail that has come in, and which of our own messages bounced. **It asks,
rather than being told by a webhook**: there is no public address for anyone
to post forged mail to, and what arrives while the site is down is still there
when it comes back. Without the key nothing is fetched, the Reply-To of
outreach mail is `Email:ReplyToAddress`, and the pages say so, so no answer is
lost; whoever reads that mailbox records it by hand.

- **Each conversation has an address of its own**, `partners+3f9a1c77be02@…`,
  the start of its id. An answer finds its thread by that, whoever sends it;
  failing that by In-Reply-To; failing that it joins the latest thread we
  wrote to that sender in the last 90 days; or it starts a new one.
- **Mail from an address no contact has, in no thread of ours, is kept and
  marked for triage**, never dropped. The same message delivered twice is
  stored once, and moves nothing twice.
- **The sender is not believed when the mail fails DMARC**: only the address
  it came to can file it.
- **HTML is reduced to its words**, and attachments are named and not kept.

The anonymous forms that send mail are throttled per address, on the submit
rather than the page view: five sign-in links or codes in fifteen minutes,
twenty signups or joins in five. The address is Cloudflare's
`CF-Connecting-IP`; behind it every reader would otherwise share one. A
sign-in code is also capped per person, because guessing at one inbox from
many addresses is what a per-address limit cannot see: five wrong codes and
that person's code is thrown away (`SignInCodeAttempts`), so a code that is
one in a million to guess gets five tries.

### Discord

In `ManyHands/ManyHands.Data/Discord`, running in the portal process like the other
workers. **The token is the switch**: with `Discord:BotToken` set,
`DiscordGateway` holds one connection and is the sender; without it,
`LoggingDiscordSender` writes what it would have sent and reports it
delivered, so a token added later does not announce months-old work.

| Does | How |
|---|---|
| Announces a published activity | One post in the announcement channel, with a public thread opened on it |
| Keeps the thread alive | "Someone just signed up for this one", naming nobody: a thread is public |
| DMs the interested | Instead of the email, for people who linked Discord. Opted out of email is opted out of DMs: one consent, two pipes |
| DMs on signup | Beside the confirmation email, never instead of it |
| `/activities`, `/mysignups`, `/link` | Slash commands on our one server; every reply is visible only to the person who asked |
| Gives the volunteer role | A sweep every 15 minutes grants `Discord:RoleId` to linked volunteers and takes back only roles it gave itself |

**Linking.** `/link` replies with a sealed, fifteen-minute link naming the
caller's Discord account. Opening it signed in on the site, and pressing the
button, links the two. Discord proves one side and the sign-in the other, so
nobody can link an account that is not theirs. An account belongs to one
person: linking it to someone moves it. Unlinking is a button on
`/volunteer/me`, and deleting someone unlinks them; either way the role goes
at the next sweep.

Nothing Discord does can fail mail. A failed DM or thread note is logged and
the row still succeeds, because a retry would send the email again. The one
Discord step that does fail its row is the announcement itself, whose claim
stays open for the retry.

The bot asks for the Guilds intent only, so the Discord application needs no
privileged intents. In the server it needs Send Messages, Create Public
Threads and Send Messages in Threads, and Manage Roles with its own role
above `Discord:RoleId`.

### On the site

Where the website meets ManyHands, each with the fallback it shows when
ManyHands is off or has nothing to say. Off, no page links to it or mentions
it; `ManyHandsGateTests` holds that, and `SiteWiringTests` the flag-on side.

| Where | On | Off |
|---|---|---|
| The account bar, top of every page | Signed out: Events, Join, **Sign in**. Signed in: "Signed in as *name*", My page, Events, **Team** for organizers, Sign out. Events, Join and Sign in load the page in full (`data-enhance-nav="false"`): enhanced navigation would leave the dialog shut | Not rendered |
| Sign in dialog, front page | Email, then the code; Join and Sign in point at each other | Not rendered, and `/volunteer/sign-in` is a 404 |
| Join dialog, front page | The signup form itself (`JoinForm`): name, email, interests. Pressing Join first checks the connection (`join.js`), and without one keeps the form and says so. It posts to `/join`; someone new is redirected to Check your email, a member already confirmed is answered in the dialog; if the database is unreachable it says so | No form and no email signup: the dialog says what joining means |
| ACT's first screen, `/act` | Sign in or join (`ActGate`): the same `JoinForm`, in a `FormMappingScope` named `act` because the front page can hold both, posting to `/act` and answering there (`/act?joined=true`); Sign in opens the Sign in dialog with `?ReturnUrl=/act`. A signed-in member gets the guided path instead (ACT.md) | The basic route, as ACT has always been |
| Events dialog, front page | What is coming up; if the database is unreachable it says so | Not rendered, and `/events` is a 404 |
| I can help | Opens Events | Opens Join |
| Small Print, cookies | Adds the sign-in cookie | One cookie |
| `/privacy` | Adds what ManyHands holds, from `Content/_manyhands/privacy.md` | The base page |

**The front page's Next event box is not ManyHands'.** It is hand-edited in
`Home.razor` and shows what PhillyPause chooses to lead with, flag on or off.
A published activity never replaces it; `SiteWiringTests` holds that. Its
RSVP link opens Events (Join us when ManyHands is off), so the event should
also be published as an activity for people to sign up to. When it is over,
it moves to the Past events dialog the box links to.

A file in `Content/_manyhands/` supplements the page with the same slug,
at its `<!-- manyhands -->` marker or else at the end, only while ManyHands is
on. A supplement for a page that does not exist stops the site starting.

## 4. Data

Postgres, one schema (`public`), defined by
[`ManyHands/ManyHands.Data/Scripts/0001_schema.sql`](../../ManyHands/ManyHands.Data/Scripts/0001_schema.sql).

| Table | Holds |
|---|---|
| `volunteers` | Everyone, with their `role` (member, organizer, admin) and the tracking code they first came by (`source`). Deletion anonymises the row |
| `activity_types` | The interest vocabulary. Reference data, inserted by the schema |
| `activities`, `activity_tags` | What needs doing, and which types each is. `slug` is its readable address and `published_at` when it was first published, which freezes the slug |
| `volunteer_interests` | What each person likes doing |
| `signups` | Who said they would come, their status, whether they checked in, and the tracking code on the link they used (`referral`) |
| `auth_tokens` | Sign-in link and code hashes (a code is hashed with its volunteer's id, `purpose` `sign-in-code`), and joining confirmations |
| `invites`, `invite_tokens` | Emailed invitations, and their link hashes, apart |
| `outbox` | Everything waiting to be sent |
| `email_messages` | Volunteers' transactional mail, as sent |
| `data_protection_keys` | The keys that sign the sign-in cookie and form tokens |
| `external_publications`, `activity_pings`, `discord_role_grants` | What has been announced, who has been pinged, which Discord roles the bot granted |
| `crm_*` | The CRM and outreach mail. A partner is a `crm_organizations` row with a `stage` (and `owner_id`, `priority`, `audience`, `tracking_code`, unique among live rows); an ask is a `crm_engagements` row with an `ask_rung` (and `activity_id`, `asked_at`, `followed_up_at`, `replied_at`); `crm_organization_links` holds how organisations know each other. `outreach_status`, `first_contacted_at`, `followed_up_at`, `replied_at` and `ask_rung` on `crm_organizations` are not read: `0006_partner_asks.sql` turned them into stages and asks |
| `federal_officials`, `sync_runs` | The officials directory and its refreshes |
| `outreach_actions` | Who contacted which official from `/act`, how and when (`0005_outreach.sql`) |

### The outbox

A write that must cause a message queues an `outbox` row in the same
transaction. `OutboxWorker` claims rows with one atomic `UPDATE`, never a lock
held across a send, and `OutboxDispatcher` turns each into mail through
`EmailDispatcher`, the only thing that sends. Every message is recorded in
`email_messages` first, and no address gets more than ten an hour, however
many activities a script signs it up for. `ReminderWorker` queues the
day-before reminders every five minutes, and `PartnerWorker` each organizer's
Monday email. For both, the row already there is the record that it went.

| `kind` | Payload | Sends |
|---|---|---|
| `signup.confirmed` | `signupId` | The confirmation, or the waitlist notice; a DM beside it if they linked Discord, and an unnamed note in the activity's thread |
| `signup.promoted` | `signupId` | "You are in", off the waitlist |
| `activity.reminder` | `signupId` | The reminder, a day before |
| `member.confirm` | `volunteerId` | Joining from the site: mints a 30-day confirm link and emails it beside the removal link. Nothing if already confirmed |
| `member.nudge` | `volunteerId` | Queued to wait three days; the one reminder, if they are still unconfirmed and reachable |
| `member.welcome` | `volunteerId` | One welcome, the first time someone joins by an accepted invite |
| `activity.published` | `activityId` | The Discord post and its thread, once (claimed in `external_publications`); then a DM to everyone interested who linked Discord, an email to everyone else, once each (claimed in `activity_pings`) |
| `invite.sent` | `inviteId` | Mints the invite link and emails it |
| `outreach.news` | `emailId` | Tells whoever is dealing with them that a partner answered, or that a message bounced |
| `partners.monday` | `volunteerId`, `on` | One organizer's partners for the week, worked out as it is sent. Nothing if `on` is not today, or they are no longer an organizer |

`0001_schema.sql` has run in production, so it is frozen: every change is a
new numbered script, and an applied script is never edited.

### Dapper and Npgsql fail at runtime, not compile time

| Trap | What happens | Fix |
|---|---|---|
| Mapping onto a value tuple | Dapper matches constructor parameters by name; a tuple's are `item1`, `item2` | Use a `record` |
| `timestamptz` → `DateTimeOffset` | Npgsql returns `DateTime`; Dapper wants an exact type match | Handler in `DapperTypeHandlers.cs` |
| `bigint` → `ulong` | Npgsql returns `long` | Handler **and** `SqlMapper.RemoveTypeMap(typeof(ulong))`: the built-in map preempts handlers for parameters |
| `text[]` → `string[]` | Npgsql reports the column as `System.Array` | Handler |
| `date` → `DateOnly` | Will not bind as a parameter | Handler |

A stub reader that reports `typeof(string[])` passes a unit test and fails
against real Postgres. Test against the real thing.

## 5. Configuration

| Key | Default | Means |
|---|---|---|
| `ManyHands:Enabled` | `false` | Everything. Off, nothing below is read |
| `ManyHands:Seed` | `false` | Run the `_seed_` scripts. Local development only |
| `ManyHands:Admins` | `[]` | Addresses that become admins when they sign in: how the first admin exists. Taking one off the list demotes nobody |
| `ConnectionStrings:ManyHands` | — | Postgres. Required when enabled |
| `Email:Provider` | `log` | `log` writes every message to the log and sends nothing; `resend` sends |
| `Email:ApiKey` | — | Resend. Required when the provider is `resend` |
| `Email:FromAddress` | `volunteer@localhost` | On a mail subdomain with its own SPF, DKIM and DMARC |
| `Email:FromName` | `PhillyPause` | |
| `Email:ReplyToAddress` | — | Where replies to a volunteer's mail go |
| `Email:PublicBaseUrl` | `http://localhost:5203` | The origin every link in an email is built on |
| `Email:OutreachAddress` | `Email:FromAddress` | Where outreach mail goes from, and replies come back to once `Email:InboundApiKey` is set |
| `Email:InboundApiKey` | — | A Resend key with full access, which reading received mail takes; `Email:ApiKey` only sends. Unset, no mail is fetched and replies to outreach go to `Email:ReplyToAddress` |
| `FederalOfficials:Enabled` | `false` | The weekly refresh of the Congress directory. Off, nothing calls out |
| `FederalOfficials:SourceUrl` | the `congress-legislators` JSON | Where the directory comes from |
| `FederalOfficials:RefreshInterval` | 7 days | How often, at most 30 days |
| `Discord:BotToken` | — | The bot. Unset, every Discord call is a log line |
| `Discord:Enabled` | `false` | Says this environment must have a bot: set with no token, startup fails |
| `Discord:GuildId` | — | PhillyPause's server. Required with a token |
| `Discord:AnnouncementChannelId` | — | Where announcements go. Unset, the server's system channel, else the first the bot may post in |
| `Discord:RoleId` | — | The role every linked volunteer holds. Unset, nobody is given one, and any the bot gave are taken back |
| `Discord:SendDelay` | 250 ms | The pause between DMs, and between role edits |
| `SYNCFUSION_LICENSE_KEY` | — | The Syncfusion Community Licence for the organizers' app, as an environment variable of that name. Unset, its pages work and show a trial banner. Locally the AppHost passes on the machine's own, falling back on Windows to the user's saved variable when it was opened before that was set. In production it is an App Platform secret |
| `Discord:RoleSyncInterval` | 15 minutes | How often roles are reconciled |

The organisation's name and its timezone, `America/New_York`, are constants
in `ManyHands/ManyHands.Core/Organisation.cs`, not configuration: there is no second
organisation to configure for. Every time in an email is Philadelphia's
clock, labelled "Eastern time". Every route is in
`ManyHands/ManyHands.Core/ManyHandsPaths.cs`: volunteers' pages under `/volunteer`,
organizers' under `/team`, and `/join` and `/events` are front-page dialogs.

Locally, secrets go in `dotnet user-secrets` on `Platform/Platform.AppHost`,
which passes its `ManyHands`, `Email`, `Discord` and `FederalOfficials`
sections on to the site (`Website.Portal` has no secrets store of its own):

```powershell
dotnet user-secrets set --project Platform/Platform.AppHost "Email:Provider" "resend"
dotnet user-secrets set --project Platform/Platform.AppHost "Email:ApiKey" "re_..."
```

In production they are App Platform environment variables
(`ManyHands__Enabled`, `ConnectionStrings__ManyHands`, `Discord__BotToken`).

## 6. Running it locally

With Docker Desktop running:

```powershell
dotnet run --project Platform/Platform.AppHost
```

The Aspire AppHost starts a Postgres 17 container and the site with
ManyHands on and seeded, and opens the dashboard at
<https://localhost:17203>: every resource, its console, and the site's
structured logs, traces (each request, with its database queries timed
inside it) and metrics. The site is at <http://localhost:5203>.

The database is **ephemeral**: every run starts from nothing, applies the
schema and seeds the fictional data in `9999_seed_dev.sql` again —
`organizer@example.test` (an admin), `ben@example.test`, `cai@example.test`,
and a little CRM. Locally, nothing survives a restart; production is
another matter (section 7). It seeds **no activities**: an invented event reads
as a real one, so the Events list starts empty, and every event on it is one
an organizer made at `/team/activity/new`.

Mail is only logged locally. To sign in, ask on `/volunteer/sign-in`: in
development, with no mail provider, the dialog shows the link and the code
it logged. Emails are in the dashboard's logs for `website`,
among them the joining email with its confirm and removal links: join on
<http://localhost:5203/join>, then find "One click to finish joining" there.
Signed in as `organizer@example.test`, `/team/members` shows the newcomer.

`dotnet run --project Website/Website.Portal` still runs the site alone, with
ManyHands off and no database. `ManyHands.Tests` starts its own container,
so `dotnet test` needs Docker running too.

## 7. Status

All of it is built and tested, flag on and flag off. It is **on in
production** at phillypause.org, with its managed Postgres
([`HOSTING.md`](../Platform/HOSTING.md) under "ManyHands"). Migration
`0001` has run there, so it is now as fixed as any other: changes go in a
new script. For now, nothing sends a volunteer to their own page: signing
in and confirming land on the front page.
