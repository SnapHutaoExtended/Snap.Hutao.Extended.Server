ARG NODE_IMAGE=node:24-bookworm-slim
FROM ${NODE_IMAGE} AS frontend
WORKDIR /web
ENV NEXT_TELEMETRY_DISABLED=1
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci
COPY frontend/ ./
RUN npm run translations && npm run build
RUN mkdir -p /portal && find out -type f \( -name '*.html' -o -name '*.txt' \) \
    -exec cp --parents -t /portal/ {} +

FROM mcr.microsoft.com/dotnet/aspnet:11.0.1 AS base
WORKDIR /app
EXPOSE 80
EXPOSE 443

ENV TZ="Asia/Shanghai"

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY ["Snap.Hutao.Extended.Server/Snap.Hutao.Extended.Server.csproj", "Snap.Hutao.Extended.Server/"]
RUN dotnet restore "Snap.Hutao.Extended.Server/Snap.Hutao.Extended.Server.csproj"
COPY . .
WORKDIR "/src/Snap.Hutao.Extended.Server"
RUN dotnet build "Snap.Hutao.Extended.Server.csproj" -c Release -o /app/build

FROM build AS publish
RUN dotnet publish "Snap.Hutao.Extended.Server.csproj" -c Release -o /app/publish /p:UseAppHost=false

RUN mkdir /app/runtime && find /app/publish -mindepth 1 -maxdepth 1 \
    ! -name wwwroot ! -name '*.staticwebassets.endpoints.json' -exec cp -a -t /app/runtime/ {} +

# Export the assets of the exact same Next.js build before activating the app image.
FROM scratch AS public-assets
COPY --from=frontend /web/out/_next/static/ /_next/static/
COPY --from=frontend /web/out/github-mark.svg /github-mark.svg
COPY Snap.Hutao.Extended.Server/wwwroot/extended-logo.png Snap.Hutao.Extended.Server/wwwroot/favicon.ico /
COPY Snap.Hutao.Extended.Server/wwwroot/css/style.css /css/style.css
COPY Snap.Hutao.Extended.Server/wwwroot/img/GachaLog.png Snap.Hutao.Extended.Server/wwwroot/img/SpiralAbyss.png /img/

FROM base AS final
WORKDIR /app
COPY --from=publish /app/runtime .
COPY --from=frontend /portal/out/ ./wwwroot/
ENTRYPOINT ["dotnet", "Snap.Hutao.Extended.Server.dll"]
