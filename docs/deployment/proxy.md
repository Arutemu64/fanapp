# Reverse proxy

Terminate HTTPS at the proxy. The [Caddy example](../../deploy/Caddyfile.example)
uses HTTP for local testing. Replace `:80` with the public hostname in production.
The proxy strips `/api` and sends requests to host port 8000, including the
uncompressed `/api/events` stream. Other traffic goes to host port 3000.
Preserve the request size limit and security headers.
Configure `Web__TrustedProxies__0` for the actual proxy address or trusted CIDR.
Keep proxy access logs free of webhook secrets.

For Caddy on the external `proxy` network, use `fanapp-api:8080` and
`fanapp-frontend:80` as upstreams. Verify [both public endpoints](monitoring.md).
