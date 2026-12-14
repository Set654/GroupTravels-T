FROM node:24-alpine AS build
WORKDIR /app

COPY --from=frontend /package.json /package-lock.json ./
RUN npm ci

COPY --from=frontend /index.html /vite.config.js ./
COPY --from=frontend /public/ ./public/
COPY --from=frontend /src/ ./src/
RUN npm run build

FROM nginx:1.30-alpine
COPY --from=build /app/dist/ /usr/share/nginx/html/
COPY deploy/web.nginx.conf /etc/nginx/conf.d/default.conf
