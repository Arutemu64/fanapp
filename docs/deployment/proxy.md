# Reverse proxy

Terminate HTTPS at the proxy. The [Caddy example](../../deploy/Caddyfile.example)
uses HTTP for local testing. Replace `:80` with the public hostname in production.
Forward every path unchanged to `APP_PORT` (default 8000), or to `fanapp-app:8080` on the
external `proxy` network. ASP.NET Core handles `/api`, static files and
browser navigation. Stripping the prefix sends requests to the SPA.
Keep `/api/events` uncompressed for streaming and preserve the request
size limit and security headers. Configure `Web__TrustedProxies__0` for
the actual proxy address or trusted CIDR. Keep proxy access logs free of
webhook secrets. Verify [public endpoints](monitoring.md).
