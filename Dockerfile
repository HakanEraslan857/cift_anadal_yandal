# 1. Derleme (Build) Aşaması
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Önce sadece .csproj kopyala (bağımlılık önbelleği için)
COPY cift_anadal_yandal/cift_anadal_yandal.csproj cift_anadal_yandal/
RUN dotnet restore cift_anadal_yandal/cift_anadal_yandal.csproj

# Tüm kaynak kodları kopyala ve Release modunda yayınla
COPY cift_anadal_yandal/ cift_anadal_yandal/
WORKDIR /src/cift_anadal_yandal
RUN dotnet publish cift_anadal_yandal.csproj -c Release -o /app/publish /p:UseAppHost=false

# 2. Çalıştırma (Runtime) Aşaması
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

COPY --from=build /app/publish .

# Yüklenen belgeler için klasörleri oluştur ve non-root 'app' kullanıcısına yazma yetkisi ver
RUN mkdir -p /app/wwwroot/uploads /app/App_Data && chown -R app:app /app/wwwroot/uploads /app/App_Data

USER app
EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080

ENTRYPOINT ["dotnet", "cift_anadal_yandal.dll"]
