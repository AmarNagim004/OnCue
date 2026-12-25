# OnCue server (M15): the web app, the ICS proxy, and accounts + sync, in one container.
# Data (accounts database, Data Protection keys) lives in /data: mount a volume there. See docs/deploy.md.
# M27: sounds from a link need ffmpeg, yt-dlp and Deno (yt-dlp runs YouTube's player JavaScript with it).
# yt-dlp is installed at build time: rebuild with --no-cache now and then, because sites change (docs/deploy.md).

# The Deno binary only, from Deno's own image (https://docs.deno.com/runtime/reference/docker/).
FROM denoland/deno:bin-2.7.7 AS deno

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/OnCue.Core/ src/OnCue.Core/
COPY src/OnCue.UI/ src/OnCue.UI/
COPY src/OnCue.Web.Client/ src/OnCue.Web.Client/
COPY src/OnCue.Web/ src/OnCue.Web/
RUN dotnet publish src/OnCue.Web/OnCue.Web.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
RUN apt-get update \
    && apt-get install -y --no-install-recommends ffmpeg python3 python3-venv ca-certificates \
    && rm -rf /var/lib/apt/lists/* \
    && python3 -m venv /opt/yt-dlp \
    && /opt/yt-dlp/bin/pip install --no-cache-dir --upgrade "yt-dlp[default]"
COPY --from=deno /deno /usr/local/bin/deno
ENV PATH="/opt/yt-dlp/bin:${PATH}" \
    DENO_DIR=/tmp/deno \
    DENO_NO_UPDATE_CHECK=1
WORKDIR /app
COPY --from=build /app .
# The server runs as the image's non-root "app" user. The entrypoint starts as root only to give /data to "app"
# (Fly.io mounts volumes owned by root), then drops privileges. CR stripped in case of a Windows checkout.
COPY deploy/entrypoint.sh /entrypoint.sh
RUN sed -i 's/\r$//' /entrypoint.sh && chmod 755 /entrypoint.sh && mkdir -p /data && chown app:app /data
# Forwarded headers: always behind the host's proxy (Caddy or Fly.io), which knows the visitor's address
# (src/OnCue.Web/Net/ClientAddress.cs). Never publish port 8080 itself: then a client could make one up.
ENV ASPNETCORE_HTTP_PORTS=8080 \
    OnCue__DataDirectory=/data \
    ASPNETCORE_FORWARDEDHEADERS_ENABLED=true
VOLUME /data
EXPOSE 8080
ENTRYPOINT ["/entrypoint.sh"]
