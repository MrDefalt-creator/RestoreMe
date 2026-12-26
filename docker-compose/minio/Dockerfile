FROM golang:1.25-bookworm AS build
WORKDIR /src
# https://github.com/minio/minio/releases/tag/RELEASE.2025-09-07T16-13-09Z
RUN git clone --depth=1 --branch RELEASE.2025-09-07T16-13-09Z https://github.com/minio/minio.git . \
    && test "$(git rev-parse HEAD)" = "07c3a429bfed433e49018cb0f78a52145d4bedeb"
RUN go mod download && go mod verify
RUN CGO_ENABLED=0 go build -p 2 -tags kqueue -trimpath -ldflags "$(go run buildscripts/gen-ldflags.go)" -o /out/minio .

FROM debian:bookworm-slim
RUN apt-get update && apt-get install -y --no-install-recommends ca-certificates curl \
    && rm -rf /var/lib/apt/lists/*
COPY --from=build /out/minio /usr/local/bin/minio
COPY --from=build /src/LICENSE /usr/share/doc/minio/LICENSE
LABEL org.opencontainers.image.source="https://github.com/minio/minio" \
      org.opencontainers.image.revision="07c3a429bfed433e49018cb0f78a52145d4bedeb"
ENTRYPOINT ["minio"]
CMD ["server", "/data", "--console-address", ":9001"]
