# Deploy: Render (free web service) + Neon (free PostgreSQL)

Free tiers change often, so check both before you start.

## 1. Database on Neon

1. Create a Neon project and a database named `qisma`.
2. Copy the connection details and write them as a .NET connection string:
   `Host=<host>;Database=qisma;Username=<user>;Password=<password>;SSL Mode=Require`

The app creates and updates its tables on startup (`Database:MigrateOnStartup`, on by default).

## 2. Web service on Render

1. New Web Service, connect the GitHub repo, runtime **Docker** (it uses the `Dockerfile` at the root).
2. Environment variables:

| Name | Value |
|---|---|
| `ConnectionStrings__qisma` | the Neon connection string |
| `ASPNETCORE_FORWARDEDHEADERS_ENABLED` | `true` (Render's proxy ends HTTPS; this keeps https links, Google sign-in and per-IP rate limits right) |
| `Authentication__Google__ClientId` | optional, see below |
| `Authentication__Google__ClientSecret` | optional |

3. Health check path: `/health/ready`.
4. The image listens on port 8080.

The free service sleeps after about 15 minutes without visitors and takes about a minute to wake.

## 3. Google sign-in (optional)

In Google Cloud Console, create an OAuth client (Web application) with the redirect URI
`https://<your-app>.onrender.com/signin-google`, then set the two variables above. Without them the app
simply hides the Google button.

## 4. Deploy from CI (optional)

Copy the service's deploy hook URL from Render into a repository secret named `RENDER_DEPLOY_HOOK_URL`.
The CI workflow calls it after every green build on `main`. Without the secret that step is skipped.
