FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:80
EXPOSE 80

# Build context is the repository root: global.json, Directory.Packages.props (central package
# versions) and nuget.config live there, next to Server/.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ["global.json", "Directory.Build.props", "Directory.Packages.props", "./"]
COPY ["Server/Api/Api.csproj", "Server/Api/"]
COPY ["Server/Domain/Domain.csproj", "Server/Domain/"]
COPY ["Server/Infrastructure/Infrastructure.csproj", "Server/Infrastructure/"]

RUN --mount=type=secret,id=nugetconfig \
    dotnet restore "Server/Api/Api.csproj" --configfile /run/secrets/nugetconfig

COPY Server/ Server/

WORKDIR "/src/Server/Api"
RUN dotnet build "Api.csproj" -c Release --no-restore -o /app/build

FROM build AS publish
RUN dotnet publish "Api.csproj" -c Release --no-restore -o /app/publish

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "Gaeco.Instance.Api.dll"]
