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
    // Latin and Cyrillic (with Ukrainian letters) cover every text of the app. Literata, for money
    // and headings, keeps its optical size axis: large figures get the display cut.
    'literata/literata-latin-opsz-normal.woff2': '@fontsource-variable/literata/files/literata-latin-opsz-normal.woff2',
    'literata/literata-cyrillic-opsz-normal.woff2': '@fontsource-variable/literata/files/literata-cyrillic-opsz-normal.woff2',
    'literata/LICENSE': '@fontsource-variable/literata/LICENSE',
    'commissioner/commissioner-latin-wght-normal.woff2': '@fontsource-variable/commissioner/files/commissioner-latin-wght-normal.woff2',
    'commissioner/commissioner-cyrillic-wght-normal.woff2': '@fontsource-variable/commissioner/files/commissioner-cyrillic-wght-normal.woff2',
    'commissioner/LICENSE': '@fontsource-variable/commissioner/LICENSE',
};

rmSync(lib, { recursive: true, force: true });
for (const [target, source] of Object.entries(files)) {
    const destination = join(lib, target);
    mkdirSync(dirname(destination), { recursive: true });
    copyFileSync(join(modules, source), destination);
    console.log(`wwwroot/lib/${target}`);
}
