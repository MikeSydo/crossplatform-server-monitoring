# Production image: the backend with the built Monitoring.Web in wwwroot (one origin, one container).
FROM node:24-alpine AS web
WORKDIR /web
COPY src/Monitoring.Web/package.json src/Monitoring.Web/package-lock.json ./
RUN npm ci
COPY src/Monitoring.Web/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/Monitoring.Shared/Monitoring.Shared.csproj src/Monitoring.Shared/
COPY src/Monitoring.Backend/Monitoring.Backend.csproj src/Monitoring.Backend/
RUN dotnet restore src/Monitoring.Backend/Monitoring.Backend.csproj
COPY src/Monitoring.Shared/ src/Monitoring.Shared/
COPY src/Monitoring.Backend/ src/Monitoring.Backend/
RUN dotnet publish src/Monitoring.Backend/Monitoring.Backend.csproj -c Release --no-restore -o /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /out .
COPY --from=web /web/dist ./wwwroot
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "Monitoring.Backend.dll"]
