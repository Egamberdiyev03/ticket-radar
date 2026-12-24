FROM mcr.microsoft.com/dotnet/sdk:10.0-noble AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src ./src
RUN dotnet publish src/TicketRadar.Worker -c Release --use-current-runtime --self-contained false -o /app \
    # The browser driver is published executable for its owner only, and the bot does not run as root.
    && chmod a+x /app/.playwright/node/linux-*/node

FROM mcr.microsoft.com/dotnet/runtime:10.0-noble
ENV PLAYWRIGHT_BROWSERS_PATH=/ms-playwright
WORKDIR /app
# Only the browser and its driver, in a layer that code changes do not rebuild.
COPY --from=build /app/.playwright ./.playwright
RUN .playwright/node/linux-*/node .playwright/package/cli.js install --with-deps --only-shell chromium \
    && rm -rf /var/lib/apt/lists/*
COPY --from=build /app ./
USER app
ENTRYPOINT ["dotnet", "TicketRadar.Worker.dll"]
