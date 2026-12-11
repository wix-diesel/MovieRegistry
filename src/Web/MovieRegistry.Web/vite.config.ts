import { build, defineConfig, loadEnv } from 'vite';
import type { Plugin } from 'vite';
import plugin from '@vitejs/plugin-react';

const licenseFileName = 'oss-licenses.json';

// 開発時も本番用のバンドルをメモリ上で生成し、同じ頒布対象のライセンスを表示する。
const serveBundledLicenses = (): Plugin => ({
    name: 'serve-bundled-licenses',
    apply: 'serve',
    configureServer(server) {
        server.middlewares.use(`/${licenseFileName}`, async (_request, response) => {
            try {
                const result = await build({
                    root: server.config.root,
                    configFile: false,
                    plugins: [plugin()],
                    logLevel: 'error',
                    build: { write: false, license: { fileName: licenseFileName } },
                });
                const outputs = Array.isArray(result) ? result : [result];
                const asset = outputs.flatMap(output => 'output' in output ? output.output : [])
                    .find(file => file.type === 'asset' && file.fileName === licenseFileName);
                if (!asset || asset.type !== 'asset') throw new Error('ライセンスJSONを生成できませんでした。');
                response.setHeader('Content-Type', 'application/json; charset=utf-8');
                response.setHeader('Cache-Control', 'no-store');
                response.end(asset.source);
            } catch (error) {
                server.config.logger.error(String(error));
                response.statusCode = 500;
                response.end('ライセンス情報を生成できませんでした。');
            }
        });
    },
});

const validateFirebaseBuild: Plugin = {
    name: 'validate-firebase-build',
    config(_config, { command, mode }) {
        if (command !== 'build') return;

        const env = loadEnv(mode, process.cwd(), 'VITE_FIREBASE_');
        const project = env.VITE_FIREBASE_PROJECT_ID ?? '';
        const domain = env.VITE_FIREBASE_AUTH_DOMAIN ?? '';
        const dnsLabel = '[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?';
        const dnsName = new RegExp(`^(?:${dnsLabel}\\.)+[a-z](?:[a-z0-9-]{0,61}[a-z0-9])?$`);
        const validDomain = domain === 'runtime' || (domain.length <= 253 && dnsName.test(domain)
            && !domain.endsWith('.firebaseapp.com') && !domain.endsWith('.web.app'));

        const hasBuildConfig = Boolean(project || env.VITE_FIREBASE_API_KEY || env.VITE_FIREBASE_APP_ID);
        const validBuildConfig = /^[a-z][a-z0-9-]{4,28}[a-z0-9]$/.test(project) && project === project.trim()
            && env.VITE_FIREBASE_API_KEY?.trim() && env.VITE_FIREBASE_APP_ID?.trim();
        if (!validDomain || domain !== domain.trim() || ((domain !== 'runtime' || hasBuildConfig) && !validBuildConfig)) {
            throw new Error('Firebase の公開設定を確認してください。');
        }
    },
};

const redirectFirebasePopupToLocalhost: Plugin = {
    name: 'redirect-firebase-popup-to-localhost',
    configureServer({ config, middlewares }) {
        if (config.env.VITE_FIREBASE_SIGN_IN_METHOD !== 'popup') return;

        middlewares.use((request, response, next) => {
            const host = request.headers.host?.match(/^127\.0\.0\.1(:[0-9]{1,5})?$/);
            if (!host) return next();

            const origin = `http://localhost${host[1] ?? ''}`;
            const { pathname, search } = new URL(request.url ?? '/', origin);
            response.writeHead(307, { Location: `${origin}${pathname}${search}` });
            response.end();
        });
    },
};

export default defineConfig({
    plugins: [validateFirebaseBuild, redirectFirebasePopupToLocalhost, plugin(), serveBundledLicenses()],
    build: { license: { fileName: licenseFileName } },
    server: { port: 58366 },
});
