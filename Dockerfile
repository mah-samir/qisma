# One image: the API serves the built Angular app from wwwroot, so the browser sees a single origin and the
# auth cookie needs no CORS. Build with `docker build -t qisma .`; docker-compose.yml adds Postgres.

# 1. Angular
FROM node:22-alpine AS client
WORKDIR /client
COPY client/package.json client/package-lock.json ./
RUN npm ci
COPY client/ ./
RUN npx ng build --configuration production

# 2. API
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/Qisma.ServiceDefaults/Qisma.ServiceDefaults.csproj src/Qisma.ServiceDefaults/
COPY src/Qisma.Api/Qisma.Api.csproj src/Qisma.Api/
RUN dotnet restore src/Qisma.Api/Qisma.Api.csproj
COPY src/Qisma.ServiceDefaults/ src/Qisma.ServiceDefaults/
COPY src/Qisma.Api/ src/Qisma.Api/
RUN dotnet publish src/Qisma.Api/Qisma.Api.csproj -c Release -o /app/publish --no-restore

# 3. Runtime
FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1
COPY --from=api /app/publish .
COPY --from=client /client/dist/client/browser ./wwwroot
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Qisma.Api.dll"]
