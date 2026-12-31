# OnlineShop API — build from the repository root:
#   docker build -f deploy/api.Dockerfile -t onlineshop-api .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first (cached until a project file or package version changes).
COPY Directory.Build.props Directory.Packages.props ./
COPY src/OnlineShop.Domain/OnlineShop.Domain.csproj src/OnlineShop.Domain/
COPY src/OnlineShop.Application/OnlineShop.Application.csproj src/OnlineShop.Application/
COPY src/OnlineShop.Infrastructure/OnlineShop.Infrastructure.csproj src/OnlineShop.Infrastructure/
COPY src/OnlineShop.Infrastructure.Migrations.PostgreSql/OnlineShop.Infrastructure.Migrations.PostgreSql.csproj src/OnlineShop.Infrastructure.Migrations.PostgreSql/
COPY src/OnlineShop.Infrastructure.Migrations.SqlServer/OnlineShop.Infrastructure.Migrations.SqlServer.csproj src/OnlineShop.Infrastructure.Migrations.SqlServer/
COPY src/OnlineShop.Infrastructure.Migrations.MySql/OnlineShop.Infrastructure.Migrations.MySql.csproj src/OnlineShop.Infrastructure.Migrations.MySql/
COPY src/OnlineShop.Api/OnlineShop.Api.csproj src/OnlineShop.Api/
RUN dotnet restore src/OnlineShop.Api/OnlineShop.Api.csproj

COPY src/ src/
# The OpenAPI document is generated for the web app during development builds, not inside the image.
RUN dotnet publish src/OnlineShop.Api/OnlineShop.Api.csproj -c Release -o /app --no-restore \
    -p:OpenApiGenerateDocuments=false -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS runtime
WORKDIR /app
COPY --from=build /app .
# The demo catalogue's pictures (site paths /demo/…), read only by image search to make their vectors.
COPY apps/web/public/demo /app/site/demo
# Uploaded images live here (a volume in docker-compose); owned by the app user so it can write.
RUN mkdir -p /app/App_Data/media && chown -R $APP_UID /app/App_Data

# Runs as the image's built-in non-root user; listens on 8080 inside the container network only.
USER $APP_UID
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_RUNNING_IN_CONTAINER=true \
    ImageSearch__SiteFilesPath=site
EXPOSE 8080
ENTRYPOINT ["dotnet", "OnlineShop.Api.dll"]
