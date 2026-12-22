# The upstream Aspire Dashboard image is distroless (no shell, curl or wget), so a
# container healthcheck is impossible. Add a static busybox binary only for probing.
FROM busybox:1.38-musl AS probe
FROM mcr.microsoft.com/dotnet/aspire-dashboard:latest
COPY --from=probe /bin/busybox /probe/busybox
