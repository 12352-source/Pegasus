# One Dockerfile for the website, the API and each nightly job (docs/10-portability-plan.md, B).
# Pick the program with PROJECT:
#   docker build -t sls-web      --build-arg PROJECT=src/Sls.Web .
#   docker build -t sls-api      --build-arg PROJECT=src/Sls.Api .
#   docker build -t sls-accrual  --build-arg PROJECT=src/Jobs/Sls.Jobs.Accrual .
# Settings come from environment variables, never the image (README, "Running in a container").

FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
ARG PROJECT=src/Sls.Web
WORKDIR /src
COPY . .
RUN dotnet publish "$PROJECT" -c Release -o /app /p:UseAppHost=false \
    && basename "$PROJECT" > /app/program-name.txt

# The ASP.NET runtime also runs the jobs, which use the same data protection and web libraries.
FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS runtime
# PDFsharp finds no fonts on its own; the letters and reports use Liberation Sans (same measurements as Arial).
RUN apt-get update \
    && apt-get install -y --no-install-recommends fonts-liberation \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app .
# Behind a load balancer the site sees plain http; trust its X-Forwarded-* headers for the address and scheme.
ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_FORWARDEDHEADERS_ENABLED=true \
    DOTNET_gcServer=0
EXPOSE 8080
USER app
# Arguments after the image name go to the program (the jobs' --as-of and --dry-run).
ENTRYPOINT ["sh", "-c", "exec dotnet \"$(cat /app/program-name.txt).dll\" \"$@\"", "--"]
