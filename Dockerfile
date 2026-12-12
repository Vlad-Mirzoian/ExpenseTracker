# syntax=docker/dockerfile:1

# Build: restore first, so that the package layer is reused while only sources change.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY ExpenseTracker.Data/ExpenseTracker.Data.csproj ExpenseTracker.Data/
COPY ExpenseTracker.Web/ExpenseTracker.Web.csproj ExpenseTracker.Web/
RUN dotnet restore ExpenseTracker.Web/ExpenseTracker.Web.csproj
COPY ExpenseTracker.Data/ ExpenseTracker.Data/
COPY ExpenseTracker.Web/ ExpenseTracker.Web/
RUN dotnet publish ExpenseTracker.Web/ExpenseTracker.Web.csproj \
        --configuration Release --no-restore --output /app -p:UseAppHost=false

# Run: ASP.NET Core runtime only, as the image's unprivileged user, HTTP on port 8080.
# Put a reverse proxy with HTTPS in front of it (see README, «Розгортання»).
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "ExpenseTracker.Web.dll"]
