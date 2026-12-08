# ---- Derleme
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY SinavDegerlendirme.Api/SinavDegerlendirme.Api.csproj SinavDegerlendirme.Api/
RUN dotnet restore SinavDegerlendirme.Api/SinavDegerlendirme.Api.csproj
COPY SinavDegerlendirme.Api/ SinavDegerlendirme.Api/
RUN dotnet publish SinavDegerlendirme.Api/SinavDegerlendirme.Api.csproj -c Release -o /app --no-restore

# ---- Çalıştırma
FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
# [RAPOR] QuestPDF (PDF rapor) Linux'ta fontconfig kitaplığı ister
# [KABUL] Yedek alma/geri yükleme için PostgreSQL 16 istemci araçları (pg_dump, pg_restore; resmî PGDG deposundan)
RUN apt-get update && apt-get install -y --no-install-recommends libfontconfig1 postgresql-common ca-certificates \
    && /usr/share/postgresql-common/pgdg/apt.postgresql.org.sh -y \
    && apt-get install -y --no-install-recommends postgresql-client-16 \
    && rm -rf /var/lib/apt/lists/*
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "SinavDegerlendirme.Api.dll"]
