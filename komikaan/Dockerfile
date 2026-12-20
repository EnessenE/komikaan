#See https://aka.ms/customizecontainer to learn how to customize your debug container and how Visual Studio uses this Dockerfile to build your images for faster debugging.

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
USER app
WORKDIR /app
EXPOSE 8080
EXPOSE 8081

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
# komikaan.Common comes from ./packages (see nuget.config), so the config and the vendored
# package have to be present before restore runs.
COPY ["nuget.config", "./"]
COPY ["packages/", "./packages/"]
COPY ["komikaan/komikaan.csproj", "komikaan/"]
RUN dotnet restore "./komikaan/./komikaan.csproj"
COPY . .
WORKDIR "/src/komikaan"
RUN dotnet build "./komikaan.csproj" -c $BUILD_CONFIGURATION -o /app/build

FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "./komikaan.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "komikaan.dll"]