// Copies the browser files of npm packages into wwwroot/lib, with their licenses.
// The copies are committed, so building and publishing the app needs no Node.js.
import { copyFileSync, mkdirSync, rmSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)), '..');
const modules = join(root, 'node_modules');
const lib = join(root, 'wwwroot', 'lib');

const files = {
    'htmx/htmx.min.js': 'htmx.org/dist/htmx.min.js',
    'htmx/LICENSE': 'htmx.org/LICENSE',
    'chartjs/chart.umd.min.js': 'chart.js/dist/chart.umd.min.js',
    'chartjs/LICENSE.md': 'chart.js/LICENSE.md',
    // Latin and Cyrillic (with Ukrainian letters) cover every text of the app.
    'inter/inter-latin-wght-normal.woff2': '@fontsource-variable/inter/files/inter-latin-wght-normal.woff2',
    'inter/inter-cyrillic-wght-normal.woff2': '@fontsource-variable/inter/files/inter-cyrillic-wght-normal.woff2',
    'inter/LICENSE': '@fontsource-variable/inter/LICENSE',
};

rmSync(lib, { recursive: true, force: true });
for (const [target, source] of Object.entries(files)) {
    const destination = join(lib, target);
    mkdirSync(dirname(destination), { recursive: true });
    copyFileSync(join(modules, source), destination);
    console.log(`wwwroot/lib/${target}`);
}
