# syntax=docker/dockerfile:1.7

ARG BUILD_IMAGE=node:26-alpine
ARG RUNTIME_IMAGE=nginx:1.30.9-alpine

FROM ${BUILD_IMAGE} AS build
WORKDIR /app

COPY package.json pnpm-lock.yaml ./
RUN npm install --global "$(node -p 'require("./package.json").packageManager')" \
    && pnpm install --frozen-lockfile

COPY tsconfig*.json vite.config.ts index.html nginx-firebase-oauth.conf.template ./
COPY public ./public
COPY src ./src

# Vite の環境変数はビルド時に注入される
ARG VITE_FRIENDS_ENABLED=false
ENV VITE_FRIENDS_ENABLED=$VITE_FRIENDS_ENABLED
ARG VITE_USER_INVITATIONS_ENABLED=false
ENV VITE_USER_INVITATIONS_ENABLED=$VITE_USER_INVITATIONS_ENABLED
ARG VITE_ANNOUNCEMENTS_BASE_URL
ENV VITE_ANNOUNCEMENTS_BASE_URL=$VITE_ANNOUNCEMENTS_BASE_URL
ARG VITE_API_BASE_URL=http://localhost:5198/api/v1
ARG VITE_REGISTER_API_BASE_URL=http://localhost:8084/api/v1
ARG VITE_USER_MANAGER_URL=http://localhost:8086/api/v1
ARG VITE_FIREBASE_PROJECT_ID
ARG VITE_FIREBASE_API_KEY
ARG VITE_FIREBASE_APP_ID
ARG VITE_FIREBASE_AUTH_DOMAIN
ENV VITE_API_BASE_URL=$VITE_API_BASE_URL
ENV VITE_REGISTER_API_BASE_URL=$VITE_REGISTER_API_BASE_URL
ENV VITE_USER_MANAGER_URL=$VITE_USER_MANAGER_URL
ENV VITE_FIREBASE_PROJECT_ID=$VITE_FIREBASE_PROJECT_ID
ENV VITE_FIREBASE_API_KEY=$VITE_FIREBASE_API_KEY
ENV VITE_FIREBASE_APP_ID=$VITE_FIREBASE_APP_ID
ENV VITE_FIREBASE_AUTH_DOMAIN=$VITE_FIREBASE_AUTH_DOMAIN

# ビルド時に project ID を指定した場合は helper にも反映する。
RUN pnpm run build \
    && sed "s/__FIREBASE_PROJECT_ID__/$VITE_FIREBASE_PROJECT_ID/g" nginx-firebase-oauth.conf.template > /tmp/firebase-oauth.conf

FROM ${RUNTIME_IMAGE} AS runtime
# ベースイメージに未反映の BusyBox と zlib のセキュリティ修正を取り込む。
RUN apk upgrade --no-cache busybox busybox-binsh ssl_client zlib
WORKDIR /usr/share/nginx/html

ARG VITE_FIREBASE_AUTH_DOMAIN
ARG VITE_FIREBASE_PROJECT_ID
# TST へのデプロイ前にパスワードログインのマーカーを検証する。
ENV MOVIE_REGISTRY_AUTH_BUILD_DOMAIN=$VITE_FIREBASE_AUTH_DOMAIN \
    MOVIE_REGISTRY_FIREBASE_BUILD_PROJECT_ID=$VITE_FIREBASE_PROJECT_ID \
    MOVIE_REGISTRY_PASSWORD_LOGIN_SUPPORTED=true
COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY nginx-firebase-oauth.conf.template /etc/nginx/firebase-oauth.conf.template
COPY --chmod=755 docker/write-deployment-config.sh /docker-entrypoint.d/40-write-deployment-config.sh
COPY --from=build /tmp/firebase-oauth.conf /etc/nginx/firebase-oauth.conf
COPY --from=build /app/dist .

EXPOSE 80

CMD ["nginx", "-g", "daemon off;"]

