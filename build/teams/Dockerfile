FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY *.csproj Directory.Packages.props *.cs appsettings.json ./
RUN dotnet publish -c Release -o /out --no-self-contained
FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build /out .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "AgentGrid.TeamsRelay.dll"]
