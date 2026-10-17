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
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "SinavDegerlendirme.Api.dll"]
