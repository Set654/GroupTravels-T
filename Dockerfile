FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY TripService.Domain/TripService.Domain.csproj TripService.Domain/
COPY TripService.Application/TripService.Application.csproj TripService.Application/
COPY TripService.Infrastructure/TripService.Infrastructure.csproj TripService.Infrastructure/
COPY TripService.Api/TripService.Api.csproj TripService.Api/
RUN dotnet restore TripService.Api/TripService.Api.csproj

COPY TripService.Domain/ TripService.Domain/
COPY TripService.Application/ TripService.Application/
COPY TripService.Infrastructure/ TripService.Infrastructure/
COPY TripService.Api/ TripService.Api/
RUN dotnet publish TripService.Api/TripService.Api.csproj -c Release --no-restore -o /out/api -p:UseAppHost=false

FROM build AS migration-script
RUN dotnet tool install dotnet-ef --tool-path /tools --version 10.0.0
RUN ConnectionStrings__DefaultConnection="Host=localhost;Database=GroupTravels;Username=ttravel" \
    /tools/dotnet-ef migrations script --configuration Release --no-build --idempotent \
    --project TripService.Infrastructure --startup-project TripService.Api \
    --context AppDbContext --output /out/migrations.sql

FROM postgres:18-alpine AS migrator
COPY --from=migration-script /out/migrations.sql /opt/ttravel/migrations.sql
USER postgres
ENTRYPOINT ["psql", "-X", "--set=ON_ERROR_STOP=1", "--file=/opt/ttravel/migrations.sql"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS api
WORKDIR /app
COPY --from=build /out/api/ ./
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "TripService.Api.dll"]
