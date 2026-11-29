FROM mcr.microsoft.com/devcontainers/dotnet:2.3.5-11.0@sha256:375b52bd26d117597baff3d65def1e03d05b9725a22215d132bb92d44d2639be

# The Kiota CLI (dotnet tool, used to generate API clients from OpenAPI specs) ships targeting
# .NET 10, not the .NET 11 SDK/runtime this repo is pinned to in global.json, and tools do not roll forward across majors.
# Install it side by side so `dotnet kiota` works without affecting what the solution itself builds against.
RUN curl -sSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh \
    && bash /tmp/dotnet-install.sh --channel 10.0 --runtime dotnet --install-dir /usr/share/dotnet \
    && rm /tmp/dotnet-install.sh
