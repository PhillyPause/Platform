# Hosting

`phillypause.org` is live. It runs on DigitalOcean App Platform, behind
Cloudflare.

| | |
|---|---|
| App | `phillypause-platform`, id `a21db074-3a86-449d-810f-edb0d48e45d6` |
| Region | `nyc` |
| Size | `apps-s-1vcpu-0.5gb` — 1 shared vCPU, 512 MiB, $5/month |
| Default ingress | `phillypause-platform-ntkmt.ondigitalocean.app` |
| Spec | [`Deploy/digitalocean/app.yaml`](../../Deploy/digitalocean/app.yaml) |

## The spec is the record

`Deploy/digitalocean/app.yaml` is what is deployed. Change it there and apply:

```bash
doctl apps update a21db074-3a86-449d-810f-edb0d48e45d6 \
  --spec Deploy/digitalocean/app.yaml
```

**Never change the app in the control panel.** The panel and the file then
disagree, the panel wins silently, and the next person reads the file and is
wrong. This has already cost one failed deploy: a bad `SOLUTION_FILE` was
corrected in the file but not applied, and the app kept building with the old
value.

This needs doctl 2.5 or later. An older one refuses the file with `unknown
field "disable_email_obfuscation"`; if `doctl version` is old after an update,
`where doctl` shows a second copy found first.

`doctl apps propose --spec …` validates a spec, and its GitHub access, without
changing anything.

## Shipping

Merge to `main`. That is the whole process.

`main` is protected and requires `build-and-test`, so nothing reaches
production that has not already built and passed on Linux in Release with
warnings as errors. The spec sets `deploy_on_push: true`, so the merge triggers
a build on App Platform. About three minutes end to end.

```bash
# watch the current deployment
doctl apps list-deployments a21db074-3a86-449d-810f-edb0d48e45d6

# read a build log, which is where failures explain themselves
doctl apps logs a21db074-3a86-449d-810f-edb0d48e45d6 \
  --deployment <id> --type build
```

There is no rollback button. To undo a release, revert the commit on `main`
through a PR; the revert deploys like anything else.

## No Dockerfile

App Platform's native .NET buildpack detects `Platform.slnx` and handles the
SDK and the publish. Three things it imposes:

- **The SDK is whatever its inventory has for the `TargetFramework`**, here
  `net10.0`; there is no `global.json`. DigitalOcean's
  [buildpack page](https://docs.digitalocean.com/products/app-platform/reference/buildpacks/dotnet/)
  is what counts, not the upstream
  [Heroku inventory](https://github.com/heroku/buildpacks-dotnet/blob/main/buildpacks/dotnet/inventory.toml),
  which runs ahead of it. Its buildpack (v0.50.5) has no 11.0 SDK: a build
  targeting `net11.0` stops with "Unsupported .NET SDK version", and the live
  site stays on the last good release. Move to a new .NET only once that page
  lists it. Within 10.0 it resolves **10.0.201**, and CI's `build-and-test`
  pins the same SDK, because an older Razor compiler rejects what a newer one
  accepts: 10.0.201 reads `@section.Heading` as the `@section` directive,
  where 10.0.4xx and 11.0 do not. When a build log shows App Platform
  resolving a newer SDK ("Resolved .NET SDK version"), move `ci.yml` to it.
- **`SOLUTION_FILE` must be a bare filename.** It rejects anything containing
  a path separator, so the buildpack cannot be aimed at a single project — it
  publishes the whole solution. That is why `Website.Client` and
  `Website.Tests` are marked `IsPublishable=false`; see the comment in
  `Website/Website.Client/Website.Client.csproj` for what happens otherwise.
- **Kestrel does not read `$PORT`.** The spec sets
  `ASPNETCORE_URLS=http://*:${PORT}`. Without it the container listens on 5000,
  the health check never answers, and the deploy fails after a long wait rather
  than a short one.

## DNS and TLS

The domain's registration and its DNS are both at Cloudflare, in the account
that signs in as `louis@phillypause.org` and holds nothing else
(`keyla`/`zod.ns.cloudflare.com`). It renews itself each July. Two records carry
the site, both **proxied**:

| Type | Name | Target |
|---|---|---|
| CNAME | `@` | `phillypause-platform-ntkmt.ondigitalocean.app` |
| CNAME | `www` | `phillypause-platform-ntkmt.ondigitalocean.app` |

Cloudflare flattens the apex CNAME, so `@` works. Because the records are
proxied, **Cloudflare terminates TLS** with its own certificate and the site
gets Cloudflare's CDN and DDoS protection.

App Platform keeps a certificate of its own for both names, so the site also
works with Cloudflare out of the way: set both records to **DNS only** and
readers go straight to DigitalOcean, with nothing lost but the settings below.
That is the way through a Cloudflare fault, or a move to another account.
It needs the spec's `domains` to have no `zone`: with one, App Platform waits
for the nameservers to be its own and never makes a certificate.

The other records are mail and proof of ownership: Google Workspace on the
apex (MX, SPF, `google._domainkey`, `google-site-verification`), Resend on
`mail.` (`resend._domainkey.mail`, `send.mail`, `rsend.mail`, and the MX that
receives), `_dmarc`, and `_gh-phillypause-o` for the GitHub organisation.

Two things to keep true:

- **SSL/TLS mode must be Full or Full (strict), not Flexible.** On Flexible,
  Cloudflare talks to App Platform over plain HTTP while `Program.cs` issues an
  HTTPS redirect in production, which is the classic redirect loop.
- `Program.cs` honours `X-Forwarded-Proto`, which is what makes that redirect
  see the real scheme through two proxies rather than looping.

What answers Cloudflare's Security Insights scan, and where each one is set:

| Setting | Value | Where |
|---|---|---|
| Always Use HTTPS | On | Cloudflare, SSL/TLS, Edge Certificates. The app cannot do it: Cloudflare reaches it over HTTPS whatever the reader used |
| Minimum TLS version | TLS 1.2 | Cloudflare, same page |
| HSTS | One year, no subdomains, no preload | The app (`AddHsts` in `Program.cs`), so Cloudflare's own HSTS stays off. `UseForwardedHeaders` must come before `UseHsts`, or no header is ever sent |
| `security.txt` | Contact `support@`, Canonical on the apex, `en` | Cloudflare, Security, Settings, Security.txt, which answers `/.well-known/security.txt` at the edge for both hosts; the scan looks only at this setting. Its `Expires` is fixed: **renew it before 7 December 2027**, a year at a time. The app serves the same file (`SecurityTxt.cs`, always a year ahead) if the setting is ever switched off |
| DMARC | `v=DMARC1; p=quarantine; pct=100;` | Cloudflare DNS, `_dmarc` TXT. Google Workspace (the apex) and Resend (`mail.`) both sign with DKIM on the domain, so our own mail passes. A new service that sends as `@phillypause.org` needs its DKIM record first, or its mail lands in spam |
| Bot Fight Mode | Off, on purpose | It challenges machines the free plan cannot exempt: mail providers posting one-click unsubscribes, calendar apps fetching `.ics` feeds, feed readers fetching `/rss.xml`. Check it is still off after any change to Cloudflare's security settings: `curl -s -o /dev/null -w '%{http_code}' https://phillypause.org/rss.xml` answers 200, not 403 |
| AI crawlers | Allowed, with AI Labyrinth on | Cloudflare, Security, Settings, Bot traffic. "Bot Preference Sync" is off, so `robots.txt` is the app's own (`wwwroot/robots.txt`) |
| Email Address Obfuscation | Off, on purpose, in both places | Cloudflare, Security, Settings, Client side abuse; and `disable_email_obfuscation` in `app.yaml`, because App Platform does it as well. It swaps every address for "[email protected]" and restores it with a script that runs only on a full page load, so after one click between pages every `mailto:` is broken. Check: `curl -s https://phillypause.org/ \| grep -c email-protection` answers 0 |
| Share site and page insights | Off, on purpose | Cloudflare, Agent Readiness, Overview. It gives search and AI services our visit counts and visitors' countries; `/privacy` says nothing is shared |

## ManyHands

ManyHands is served by this same component, so the spec has one ingress rule
and always will (PLAN.md §2.2). It is **on in production**: the spec sets
`ManyHands__Enabled` and attaches the managed Postgres below. Every key is in
[`MANYHANDS.md`](../ManyHands/MANYHANDS.md) §5.

| | |
|---|---|
| Database | `phillypause-pg`, id `54cfd158-cc1b-47b7-a668-f3861f96dfd9`, Postgres 17, `nyc3` |
| Size | `db-s-1vcpu-1gb`, one node, about $15/month |
| Database name | `manyhands`, as `doadmin` |
| Backups | Daily, with seven days of point-in-time restore, kept by DigitalOcean |
| Reached from | The app alone: attaching it as a component put the app in its trusted sources |

The connection string is built in the spec from the component's bindable
variables (`${db.HOSTNAME}` and the rest), so no password is in the file.

**It holds real people's details. It is never wiped, reset or rewritten
without a current backup to reload from.** Restoring is a fork from a
backup or a point in time (`doctl databases fork`), never an edit in place.

### Switching it on

In this order, each through `app.yaml` and `doctl apps update`, never the
control panel. Secrets go in as `type: SECRET`; App Platform encrypts them,
and only the encrypted `EV[...]` form that `doctl apps spec get` hands back is
committed.

1. **A managed Postgres** in the app's region. Add the app to its trusted
   sources. The connection string is Npgsql's key-value form, not the
   `postgresql://` URL App Platform offers, so it is set by hand:
   `ConnectionStrings__ManyHands` = `Host=…;Port=25060;Database=…;Username=…;Password=…;SSL Mode=Require`.
   The schema is applied at startup; nothing else is run.
2. **Mail.** A Resend account, with a sending subdomain verified (SPF, DKIM
   and DMARC records at Cloudflare). Then `Email__Provider` = `resend`,
   `Email__ApiKey` (secret), `Email__FromAddress` on that subdomain, and
   `Email__PublicBaseUrl` = `https://phillypause.org`. Outreach mail goes from
   `Email__OutreachAddress` on the same subdomain.
3. **The first admin**: `ManyHands__Admins__0` = their address. They become
   admin the first time they sign in.
4. **Optional, any time later**: `Discord__BotToken` (secret),
   `Discord__GuildId`, `Discord__RoleId`; `FederalOfficials__Enabled` = `true`; and
   answers to outreach mail inside ManyHands. For those, turn on receiving for
   the mail subdomain at Resend, add the MX record it shows at Cloudflare
   (the only one on that name, so the domain's own mail is untouched), and set
   `Email__InboundApiKey` (secret), a second Resend key, with full access.
5. **The flag**: `ManyHands__Enabled` = `true`, last, so the deploy that turns
   it on has everything it needs. Startup fails loudly on a missing
   connection string or mail key, and the previous deployment keeps serving.

Off again is the flag alone. The Join dialog loses its form, there is no
account bar, and the database keeps everything until it is wanted.

## The action centre

`/act` works with nothing set. Two things make it better, each an
environment variable in `app.yaml`, applied with `doctl apps update`
(keys in [`ACT.md`](../Website/ACT.md)):

1. **Address lookup**: `Act__LookupEnabled` = `true`, which `app.yaml`
   sets: ACT starts with an address. The Census Bureau's geocoder needs no
   key or account.
2. **Drafting help**: `DeepInfra__ApiKey`, `type: SECRET`, from a DeepInfra
   account. Optionally `DeepInfra__Model`.

## Tokens

`doctl` needs a token with `app:create`, `app:read`, `app:update` and
`database:read`. The last is because the app has a database attached:
`doctl apps update` reads it, and fails with "missing the required
permission database:read" without it. No `domain:*` scopes: DNS lives at
Cloudflare, not DigitalOcean. Each PC keeps its own token, in doctl's
`phillypause` context (`doctl auth init --context phillypause`).
Generate it inside the team that owns the app — a token is scoped to its team,
and apps do not move between teams.
