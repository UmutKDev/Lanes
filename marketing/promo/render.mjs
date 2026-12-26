// Renders promo.html to lanes-promo.mp4, the README hero image and the
// social preview. Needs Node with Playwright and ffmpeg on PATH.
//   node marketing/promo/render.mjs [outDir]
import { createRequire } from 'node:module';
import { spawn } from 'node:child_process';
import { mkdirSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));
// Plain require so a global Playwright install (NODE_PATH) works too.
const { chromium } = createRequire(import.meta.url)('playwright');
const out = resolve(process.argv[2] ?? join(here, '..', '..', 'site', 'assets'));
mkdirSync(out, { recursive: true });
const FPS = 30;

const browser = await chromium.launch();
const page = await browser.newPage({ viewport: { width: 1920, height: 1080 } });

// Stills
await page.goto(pathToFileURL(join(here, 'promo.html')).href + '?mode=hero');
await page.waitForTimeout(300);
await page.screenshot({ path: join(out, 'hero.png') });
const og = await browser.newPage({ viewport: { width: 1280, height: 640 } });
await og.goto(pathToFileURL(join(here, 'og.html')).href);
await og.waitForTimeout(300);
await og.screenshot({ path: join(out, 'social-preview.png') });

// Video: one screenshot per frame, piped into ffmpeg.
await page.goto(pathToFileURL(join(here, 'promo.html')).href + '?manual=1');
await page.waitForTimeout(300);
const duration = await page.evaluate(() => window.LANES_DURATION);
const ff = spawn('ffmpeg', ['-y', '-loglevel', 'error', '-f', 'image2pipe', '-framerate', String(FPS), '-i', '-',
  '-c:v', 'libx264', '-pix_fmt', 'yuv420p', '-preset', 'slow', '-crf', '22', '-movflags', '+faststart',
  join(out, 'lanes-promo.mp4')], { stdio: ['pipe', 'inherit', 'inherit'] });
const frames = Math.round(duration * FPS);
for (let i = 0; i < frames; i++) {
  await page.evaluate(t => window.LANES_RENDER(t), i / FPS);
  const buf = await page.screenshot({ type: 'jpeg', quality: 92 });
  if (!ff.stdin.write(buf)) await new Promise(r => ff.stdin.once('drain', r));
}
ff.stdin.end();
await new Promise((res, rej) => ff.on('close', c => c === 0 ? res() : rej(new Error('ffmpeg ' + c))));
await page.goto(pathToFileURL(join(here, 'promo.html')).href + '?t=14.5');
await page.waitForTimeout(200);
await page.screenshot({ path: join(out, 'lanes-promo-poster.jpg'), type: 'jpeg', quality: 88 });
await browser.close();
console.log('wrote', out);
