# One file for every service, chosen with the build argument SERVICE.

FROM mcr.microsoft.com/dotnet/sdk:10.0.405 AS build
WORKDIR /repo
COPY global.json ./
COPY src src
# Every image shares this stage, so all services are compiled only once.
RUN set -e; for project in src/Services/*/; do \
        dotnet publish "$project" --configuration Release --output "/out/$(basename "$project")"; \
    done

FROM mcr.microsoft.com/dotnet/aspnet:10.0
ARG SERVICE
WORKDIR /app
COPY --from=build /out/$SERVICE ./
# A user without administrator rights, defined by the base image.
USER $APP_UID
# The name of the program is given in docker-compose.yml. A shell could fill it in here, but it would
# drop settings with a "-" in their name, such as the address of the "change-requests" cluster.
ENTRYPOINT ["dotnet"]
