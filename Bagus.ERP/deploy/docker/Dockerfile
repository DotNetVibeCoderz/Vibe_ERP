# docker build -f deploy/docker/Dockerfile --target web -t bagus-erp-web .
# docker build -f deploy/docker/Dockerfile --target worker -t bagus-erp-worker .
FROM mcr.microsoft.com/dotnet/sdk:10.0-noble AS build
WORKDIR /repo
COPY . .
RUN dotnet publish src/Host/BagusErp.Web -c Release -o /out/web -p:UseAppHost=false \
 && dotnet publish src/Host/BagusErp.Worker -c Release -o /out/worker -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble AS base
WORKDIR /app
RUN mkdir -p /data/keys /data/files /plugins && chown -R $APP_UID /data
ENV DataProtection__Path=/data/keys Storage__Path=/data/files Plugins__Path=/plugins
VOLUME /data
USER $APP_UID

FROM base AS worker
COPY --from=build /out/worker .
ENTRYPOINT ["dotnet", "BagusErp.Worker.dll"]

FROM base AS web
COPY --from=build /out/web .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "BagusErp.Web.dll"]
