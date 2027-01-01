# Build:  docker build -t demo-api .
# Run:    docker run --rm -p 8080:8080 -e Authentication__ApiKeys__my_app="<your key>" demo-api
# Then:   curl -H "X-Api-Key: <your key>" http://localhost:8080/accounts
#
# The image uses the in-memory database by default. To use SQL Server instead, see the README.
# Pre-built images (linux/amd64 and linux/arm64): ghcr.io/pankaj60142/demo

# ---- Build stage ----
# Runs on the build machine's own platform and cross-compiles for the target platform,
# so an arm64 image builds quickly on an amd64 machine (no emulation).
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:11.0 AS build
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1
ARG TARGETARCH
WORKDIR /src

# Restore first, so this layer is cached until a project file changes.
COPY global.json Demo.sln ./
COPY Demo/Demo.csproj Demo/
COPY Demo.Tests/Demo.Tests.csproj Demo.Tests/
RUN dotnet restore Demo/Demo.csproj --arch $TARGETARCH

COPY . .
RUN dotnet publish Demo/Demo.csproj --configuration Release --no-restore --arch $TARGETARCH --self-contained false --output /app/publish \
 && mkdir /app/logs

# ---- Runtime stage ----
# No RUN steps here: they would have to execute target-platform programs.
FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS final
WORKDIR /app

COPY --from=build /app/publish .

# log4net writes Logs/WebApp.log next to the app; the app runs as the non-root "app" user.
COPY --from=build --chown=$APP_UID /app/logs /app/Logs

ENV Database__Provider=InMemory
EXPOSE 8080
USER $APP_UID

ENTRYPOINT ["dotnet", "Demo.dll"]
