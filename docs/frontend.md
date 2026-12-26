# Front-end (phase 7)

An Angular app in `web/`: standalone components, signals, the new control flow (`@if` / `@for`), lazy-loaded routes and
no UI framework (about 100 kB transferred). It looks like an internal tool on purpose: tables, badges, one accent colour.

```mermaid
flowchart LR
    browser[Browser: Angular SPA] -->|1 authorization code + PKCE| kc[Keycloak :8080]
    browser -->|2 /api + Bearer JWT| dev[ng serve :4200<br/>proxy]
    dev --> api[Evidence API]
```

## Screens

| Route | Who | What it does |
|---|---|---|
| `/case-files` | any signed-in role | List (newest first), create (Investigator) |
| `/case-files/:id` | any signed-in role | Items, upload with progress (Investigator, open case only), seal (Custodian) |
| `/evidence/:id` | any signed-in role | Details, **custody timeline**, AI proposals, download (Investigator/Custodian), transfer (Custodian), analyse (Investigator) |
| `/inbox` | any signed-in role; approve = Custodian | Every pending proposal across case files |
| `/verify`, `/verify/:id` | **anyone** | Check an item by id, or a file by dropping it |

## Decisions worth knowing

- **Authentication**: `angular-auth-oidc-client`, code flow with PKCE against the public client `custodychain-web`
  (already in `keycloak/realm-export.json`). Tokens live in the library's session storage; silent renew uses the refresh
  token. The interceptor only attaches the token to `/api/` URLs.
- **Roles in the UI are cosmetic.** `AuthService` reads the `roles` claim of the access token to decide which buttons to
  show. Every action is authorised again by the API, and a 403 is turned into a sentence (`core/problem.ts`).
- **No CORS.** In development `ng serve` proxies `/api` (`web/proxy.conf.js`), taking the API address from the variable
  Aspire injects for the `evidence-api` reference. The browser only talks to Keycloak (whose client lists the origin) and to
  its own origin. A real deployment would put the SPA and the API behind one reverse proxy for the same reason.
- **Reading content is explicit.** The app never fetches `/content` to render a preview: each read is a custody event
  (business rule 5), so *Download* is a button and the event is announced afterwards.
- **Upload progress is honest.** The bar stops at 99 % and says the server is hashing and storing, because the browser
  finishes sending before the server finishes working. The hash shown after the upload is the server's.
- **The inbox shows what the AI will do, never the text.** A redaction proposal only carries offsets, so the UI shows
  counts per kind (`Name × 2`, `DniNie × 1`) and the lowest confidence.
- **Verification is public** and shows its evidence: recomputed vs stored hash, the chain replay, and for each event the
  contract, transaction, leaf, computed root and the root read from the chain, so a sceptic can repeat the last step.
- **Conflicts are shown, not hidden.** If two custodians approve the same proposal, the loser sees the API's 409 message
  and the inbox reloads.

## Running and testing

```bash
dotnet run --project src/CustodyChain.AppHost     # starts everything, web on http://localhost:4200
cd web && npm ci
npm start                                          # standalone: set EVIDENCE_API_URL=http://localhost:<api port>
npm test -- --watch=false                          # Vitest through `ng test`
npm run build
```

Unit tests cover the formatting and error-message helpers, the proposal summary, and the verification and inbox pages
with a mocked `ApiService` (including the 404 and 409 paths). The login, create, upload, timeline and verification flows
were also run by hand in a real browser against the real API, PostgreSQL, Azurite and Keycloak.

## Not done

- No end-to-end suite in CI (it would need the whole AppHost or a Testcontainers stack plus a browser).
- No explicit *reject* for a proposal (needs an API change, see the roadmap).
- English only, light theme only, no i18n.
