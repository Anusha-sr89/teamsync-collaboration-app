# TeamSync — Real-Time Team Collaboration Platform

A full-stack collaboration app: real-time messaging, role-based workspaces, a live drag-and-drop
kanban board, presence indicators, and AI-powered smart suggestions — built on ASP.NET Core,
SignalR, SQL Server, Redis, and Azure OpenAI.

```
TeamSyncApp/
├── server/TeamSync.Api/     ASP.NET Core 8 Web API + SignalR hub
├── client/                  Static HTML/CSS/JS frontend (no build step required)
└── azure-pipelines.yml      Azure DevOps CI/CD pipeline
```

## What's implemented

| Feature | How |
|---|---|
| Real-time chat | SignalR hub (`CollaborationHub`) + REST persistence |
| Live cursors & typing indicators | SignalR ephemeral events |
| Drag-and-drop kanban board | REST write + SignalR broadcast to other clients |
| Presence ("online now") | `IDistributedCache` (Redis in prod, in-memory locally) |
| JWT auth | ASP.NET Identity + `System.IdentityModel.Tokens.Jwt` |
| RBAC | `WorkspaceMember.Role` checked per-request (`WorkspaceAuthService`) |
| AI smart suggestions | Azure OpenAI Chat Completions REST API |
| Horizontal scaling | Redis backplane for SignalR + Redis-backed presence cache |
| CI/CD | Azure DevOps pipeline → Azure App Service (API) + Static Web App (client) |

---

## 1. Prerequisites

- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- SQL Server (LocalDB, a Docker container, or Azure SQL) — see step 2
- (Optional, recommended for the full "enterprise" story) Redis — Docker is the easiest local option
- VS Code or Visual Studio 2022
- A modern browser

You do **not** need Node.js — the frontend is plain HTML/CSS/JS served as static files.

---

## 2. Run SQL Server locally (Docker)

```bash
docker run -e "ACCEPT_EULA=Y" -e "SA_PASSWORD=YourStrong!Passw0rd" \
  -p 1433:1433 --name teamsync-sql -d mcr.microsoft.com/mssql/server:2022-latest
```

(Or use SQL Server LocalDB on Windows / an existing instance — just update the connection string.)

## 3. (Optional) Run Redis locally

```bash
docker run -p 6379:6379 --name teamsync-redis -d redis:7
```

If you skip this, leave `"UseRedis": false` in `appsettings.json` — the app automatically falls
back to an in-memory cache and a single-server SignalR setup, so everything still works for local
development and demos.

---

## 4. Configure the API

Open `server/TeamSync.Api/appsettings.json` and update:

```json
"ConnectionStrings": {
  "DefaultConnection": "Server=localhost,1433;Database=TeamSyncDb;User Id=sa;Password=YourStrong!Passw0rd;TrustServerCertificate=True;",
  "Redis": "localhost:6379"
},
"Jwt": {
  "Key": "<a long random string, 32+ characters>"
},
"AzureOpenAI": {
  "Endpoint": "https://YOUR-RESOURCE-NAME.openai.azure.com/",
  "ApiKey": "<your key>",
  "Deployment": "<your deployment name, e.g. gpt-4o-mini>"
}
```

> Don't have an Azure OpenAI resource yet? Leave the defaults — the AI endpoints degrade
> gracefully and return a friendly placeholder message instead of erroring, so the rest of the
> app (chat, boards, presence, auth) is fully demoable without it.

**Better for secrets:** instead of editing `appsettings.json` directly, use .NET user-secrets so
real keys never get committed:

```bash
cd server/TeamSync.Api
dotnet user-secrets init
dotnet user-secrets set "Jwt:Key" "your-long-random-secret-key-here"
dotnet user-secrets set "AzureOpenAI:ApiKey" "your-azure-openai-key"
```

## 5. Create the database (EF Core migrations)

```bash
cd server/TeamSync.Api
dotnet tool install --global dotnet-ef   # one-time, skip if already installed
dotnet ef migrations add InitialCreate
dotnet ef database update
```

(`Program.cs` also calls `db.Database.Migrate()` automatically on startup, so once a migration
exists you can usually just run the app and it will apply it.)

## 6. Run the API

```bash
cd server/TeamSync.Api
dotnet restore
dotnet run
```

The API starts on `https://localhost:5001` (check the console output for the exact port) with
Swagger UI at `https://localhost:5001/swagger` — use it to register a user and grab a token to
explore endpoints manually if you like.

## 7. Run the frontend

The frontend is static files — any local server works. Easiest with VS Code's **Live Server**
extension (matches your existing workflow):

1. Open the `client/` folder in VS Code.
2. Right-click `index.html` → **Open with Live Server** (defaults to `http://localhost:5500`).

Or with Python:

```bash
cd client
python -m http.server 5500
```

Before first run, confirm the API URL the client points to. Add this line right before the
`<script src="js/api.js">` tag in **both** `index.html` and `app.html` if your API runs on a
different port than `https://localhost:5001`:

```html
<script>window.TEAMSYNC_API_BASE_URL = 'https://localhost:5001';</script>
```

Also make sure `Cors:AllowedOrigins` in `appsettings.json` includes whatever origin Live Server
actually uses (`http://127.0.0.1:5500` and `http://localhost:5500` are included by default).

## 8. Try it out

1. Open `http://localhost:5500` → **Create one** → register an account.
2. You'll land on the app shell with a default workspace, `#general` channel, and a 4-column
   board already created for you.
3. Open the same URL in a second browser (or an incognito window), register a second account,
   and have the workspace owner invite that email via `POST /api/workspaces/{id}/invite` in
   Swagger (member-invite UI is a natural next addition to the client).
4. Send messages, drag cards across columns, and watch both windows update live. Click
   **✨ Suggest reply** or **✨ Break down** on a card to try the AI panel.

---

## Deploying to Azure (matches the pipeline in `azure-pipelines.yml`)

1. **Azure SQL Database** — create a server + database, then update `DefaultConnection` (use a
   Key Vault reference or App Service connection string setting in production, not plain text).
2. **Azure Cache for Redis** — create a Basic/Standard instance, set `UseRedis: true` and the
   `Redis` connection string in App Service configuration.
3. **Azure OpenAI** — create a resource, deploy a chat model (e.g. `gpt-4o-mini`), copy the
   endpoint + key + deployment name into App Service configuration.
4. **Azure App Service (Linux, .NET 8)** — hosts the API.
5. **Azure Static Web Apps** (or a Storage Account with static website hosting) — hosts `client/`.
6. **Azure DevOps** — create a pipeline pointing at `azure-pipelines.yml`, add the pipeline
   variables (`azureSubscription`, `appServiceName`, `staticWebAppToken`) under
   *Pipelines → Library*, and push to `main` to trigger build + deploy.

---

## Architecture notes worth mentioning in an interview

- **REST writes, SignalR broadcasts.** Chat messages and task moves are persisted over plain
  HTTP first (reliable, retryable, normal status codes), then the result is broadcast over
  SignalR. The hub itself never touches the database — it's a pure fan-out layer.
- **Workspace-scoped RBAC, not JWT-claim RBAC.** A user's role can differ per workspace (Owner
  in one, Guest in another), so roles live in `WorkspaceMember` and are checked per-request via
  `IWorkspaceAuthService`, rather than baked into the JWT at login time.
- **Presence in a distributed cache, not SQL.** Online/offline status is high-churn, short-lived
  data. Storing it in `IDistributedCache` (Redis in prod) keeps SQL Server free of write
  pressure and — critically — keeps presence consistent across multiple horizontally-scaled API
  instances, since they all read/write the same shared cache instead of local memory.
- **Redis SignalR backplane.** Without it, a client connected to App Service instance A would
  never see a broadcast that originated on instance B. The backplane fans messages out across
  all instances, which is what makes "horizontal scaling" in the feature list actually true
  rather than aspirational.
- **AI service is provider-agnostic by design.** `IAiSuggestionService` hides the Azure OpenAI
  HTTP call behind an interface, so swapping providers later is a new implementation, not a
  rewrite of every controller that uses it.

## Suggested next steps if you want to extend this further

- Document co-editing (the "Notion" half of the pitch) — could use a CRDT library (e.g. Yjs) over
  a dedicated SignalR hub method, or a simple operational-transform diff/patch endpoint.
- Member-invite UI in the client (the API endpoint already exists).
- Refresh tokens (current JWTs are access-token-only with a fixed expiry).
- A `TeamSync.Api.Tests` project (xUnit) — the pipeline already has a test stage wired up and
  waiting for it.
