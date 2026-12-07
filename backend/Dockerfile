FROM mcr.microsoft.com/dotnet/sdk:10.0-noble AS build
WORKDIR /src
COPY src/UpnvjSuruh.Api/UpnvjSuruh.Api.csproj src/UpnvjSuruh.Api/
RUN dotnet restore src/UpnvjSuruh.Api/UpnvjSuruh.Api.csproj
COPY src/UpnvjSuruh.Api/ src/UpnvjSuruh.Api/
RUN dotnet publish src/UpnvjSuruh.Api/UpnvjSuruh.Api.csproj -c Release --no-restore -o /out /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble
RUN apt-get update \
    && apt-get install -y --no-install-recommends tesseract-ocr tesseract-ocr-eng \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /out/ ./
RUN mkdir -p /app/berkas/bukti /app/berkas/ktm && chown -R app:app /app/berkas
ENV PORT=8080
EXPOSE 8080
USER app
ENTRYPOINT ["sh", "-c", "exec dotnet UpnvjSuruh.Api.dll --urls http://0.0.0.0:${PORT:-8080}"]
