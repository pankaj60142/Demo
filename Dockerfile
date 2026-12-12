# Build:  docker build -t demo-api .
# Run:    docker run --rm -p 8080:8080 demo-api
# Then:   http://localhost:8080/Account/GetAllAccounts
#
# The image uses the in-memory database by default. To use SQL Server instead, see the README.

# ---- Build stage ----
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1
WORKDIR /src

# Restore first, so this layer is cached until a project file changes.
COPY global.json Demo.sln ./
COPY Demo/Demo.csproj Demo/
COPY Demo.Tests/Demo.Tests.csproj Demo.Tests/
RUN dotnet restore Demo/Demo.csproj

COPY . .
RUN dotnet publish Demo/Demo.csproj --configuration Release --no-restore --output /app/publish

# ---- Runtime stage ----
FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS final
WORKDIR /app

COPY --from=build /app/publish .

# log4net writes Logs/WebApp.log next to the app; the app runs as the non-root "app" user.
RUN mkdir -p /app/Logs && chown "$APP_UID" /app/Logs

ENV Database__Provider=InMemory
EXPOSE 8080
USER $APP_UID

ENTRYPOINT ["dotnet", "Demo.dll"]
