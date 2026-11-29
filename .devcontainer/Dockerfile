FROM mcr.microsoft.com/devcontainers/dotnet:3.0.1-11.0@sha256:e1ad6d87ed91afc347d9efd214531268f0f83bace13a9309ccdf162dd2876bf5

# The Kiota CLI (dotnet tool, used to generate API clients from OpenAPI specs) ships targeting
# .NET 10, not the .NET 11 SDK/runtime this repo is pinned to in global.json, and tools do not roll forward across majors.
# Install it side by side so `dotnet kiota` works without affecting what the solution itself builds against.
RUN curl -sSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh \
    && bash /tmp/dotnet-install.sh --channel 10.0 --runtime dotnet --install-dir /usr/share/dotnet \
    && rm /tmp/dotnet-install.sh
