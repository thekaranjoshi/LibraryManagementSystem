FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY LibraryManagementSystem.csproj ./
RUN dotnet restore LibraryManagementSystem.csproj
COPY . .
RUN dotnet publish LibraryManagementSystem.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENTRYPOINT ["dotnet", "LibraryManagementSystem.dll"]
