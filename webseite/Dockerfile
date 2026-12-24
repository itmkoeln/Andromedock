# Die Webseite aus docs/ mit nginx, ohne Administratorrechte im Container.
FROM nginxinc/nginx-unprivileged:1.29-alpine
ENV ADRESSE=/
COPY webseite/nginx.conf.template /etc/nginx/templates/default.conf.template
COPY docs /usr/share/nginx/html
HEALTHCHECK --interval=60s --timeout=3s --start-period=5s CMD wget -qO /dev/null http://127.0.0.1:8080/ || exit 1
