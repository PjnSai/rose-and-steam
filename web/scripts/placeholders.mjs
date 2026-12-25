// Draws the stand-in pictures for the sample data, until there are real photos.
// Run from web/: node scripts/placeholders.mjs
import { mkdirSync, readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import sharp from 'sharp';
import { cakes, cakeShades } from './placeholder-cakes.mjs';

const shared = new URL('../../shared/', import.meta.url);
const data = JSON.parse(readFileSync(new URL('sample-site.json', shared), 'utf8'));

const shade = (id, inner, outer) =>
  `<radialGradient id="${id}" cx="0.45" cy="0.35" r="0.75">` +
  `<stop offset="0" stop-color="${inner}"/><stop offset="1" stop-color="${outer}"/>` +
  `</radialGradient>`;
const shades = [
  shade('crust', '#f7cf84', '#b0702a'),
  shade('dough', '#ffffff', '#d9cfc0'),
  shade('custard', '#ffd95a', '#e59a12'),
  shade('pastry', '#f3d9a4', '#c4904a'),
  shade('icing', '#ffffff', '#e4ddd6'),
].join('');

const oval = (x, y, rx, ry, fill) =>
  `<ellipse cx="${x}" cy="${y}" rx="${rx}" ry="${ry}" fill="${fill}"/>`;
const shadow = (x, y, rx) => oval(x, y, rx, rx * 0.16, 'rgba(70,40,10,0.22)');

// Each shape is drawn about 300 wide, centred on (0, 0)
const shapes = {
  baked: () =>
    shadow(0, 92, 165) +
    `<path d="M-160 60 C-165 -60 -80 -110 0 -110 C80 -110 165 -60 160 60 C150 105 -150 105 -160 60Z" fill="url(#crust)"/>` +
    `<path d="M-90 -55 L-20 -5 M-30 -85 L60 -20 M40 -90 L110 -35 M-60 -15 L-110 25 M20 -55 L-50 20 M90 -55 L30 15" stroke="#fbe3ad" stroke-width="9" stroke-linecap="round" fill="none" opacity="0.7"/>`,
  steamed: () =>
    shadow(0, 92, 150) +
    `<path d="M-145 65 C-150 -40 -70 -105 0 -105 C70 -105 150 -40 145 65 C130 108 -130 108 -145 65Z" fill="url(#dough)"/>` +
    `<path d="M0 -98 C-8 -70 -34 -52 -62 -46 M0 -98 C-2 -68 -10 -48 -20 -32 M0 -98 C8 -70 24 -50 46 -38 M0 -98 C16 -80 44 -70 74 -66" stroke="#bfb3a0" stroke-width="6" stroke-linecap="round" fill="none"/>`,
  tart: () =>
    shadow(0, 70, 170) +
    oval(0, 10, 165, 112, 'url(#pastry)') +
    `<ellipse cx="0" cy="8" rx="146" ry="96" fill="none" stroke="#a9742f" stroke-width="16" stroke-dasharray="14 14"/>` +
    oval(0, 4, 118, 76, 'url(#custard)') +
    oval(-38, -20, 34, 13, 'rgba(255,255,255,0.5)'),
  cupcake: () =>
    shadow(0, 130, 120) +
    `<path d="M-100 0 L-72 128 L72 128 L100 0Z" fill="#c9b59a"/>` +
    `<path d="M-60 6 L-44 126 M-20 8 L-15 127 M20 8 L15 127 M60 6 L44 126" stroke="#b39c7c" stroke-width="7"/>` +
    `<path d="M-118 8 C-130 -70 -60 -125 0 -125 C60 -125 130 -70 118 8 C80 36 -80 36 -118 8Z" fill="url(#crust)"/>`,
  roll: () =>
    shadow(0, 105, 190) +
    `<rect x="-60" y="-105" width="240" height="210" rx="100" fill="url(#crust)"/>` +
    oval(-70, 0, 105, 105, 'url(#pastry)') +
    `<path d="M-70 0 C-52 -18 -36 6 -52 24 C-74 48 -116 26 -112 -10 C-108 -52 -60 -72 -26 -46 C14 -14 6 50 -34 70" stroke="#fff6e6" stroke-width="20" stroke-linecap="round" fill="none"/>`,
  cake: () =>
    shadow(0, 190, 250) +
    `<path d="M-200 -80 L-200 150 C-200 200 200 200 200 150 L200 -80Z" fill="url(#icing)"/>` +
    oval(0, -80, 200, 52, '#fbf8f4') +
    [
      [-120, -92, 32, '#c8243f'],
      [-62, -112, 28, '#3b2f6b'],
      [-4, -98, 36, '#c8243f'],
      [58, -114, 27, '#3b2f6b'],
      [112, -90, 33, '#c8243f'],
      [-78, -70, 22, '#8c1d4a'],
      [66, -70, 24, '#8c1d4a'],
    ]
      .map(([x, y, r, fill]) => oval(x, y, r, r * 0.95, fill))
      .join(''),
};

// Where the shapes go on each size of picture: x, y, scale
const layouts = {
  one: [[600, 450, 1.9]],
  two: [
    [430, 410, 1.45],
    [780, 540, 1.45],
  ],
  three: [
    [390, 360, 1.25],
    [800, 380, 1.25],
    [590, 600, 1.3],
  ],
  cake: [[600, 470, 1.55]],
  hero: [
    [270, 430, 1.05, 'steamed'],
    [640, 330, 1.2, 'baked'],
    [1030, 380, 1.15, 'tart'],
    [1340, 520, 1.1, 'steamed'],
    [470, 610, 1.25, 'baked'],
    [890, 620, 1.2, 'steamed'],
  ],
};

function svg(width, height, mat, placed, turn) {
  const slats = Array.from({ length: Math.ceil(height / 34) }, (_, i) => {
    const y = height * 0.14 + i * 34;
    return `<rect x="${width * 0.07}" y="${y}" width="${width * 0.86}" height="22" rx="8" fill="${i % 2 ? '#cbb27c' : '#d8c290'}"/>`;
  }).slice(0, Math.floor((height * 0.72) / 34));
  return (
    `<svg xmlns="http://www.w3.org/2000/svg" width="${width}" height="${height}">` +
    `<defs>${shades}</defs><rect width="${width}" height="${height}" fill="#f1ebe2"/>` +
    (mat ? slats.join('') : '') +
    placed
      .map(
        ([x, y, scale, shape], i) =>
          `<g transform="translate(${x} ${y}) rotate(${turn * (i % 2 ? -1 : 1)}) scale(${scale})">${shapes[shape]()}</g>`,
      )
      .join('') +
    `</svg>`
  );
}

async function draw(photo, shape, layout, turn = 0) {
  const placed = layouts[layout].map(([x, y, scale, own]) => [x, y, scale, own ?? shape]);
  const picture = svg(photo.width, photo.height, shape !== 'cake', placed, turn);
  await sharp(Buffer.from(picture))
    .webp({ quality: 82 })
    .toFile(fileURLToPath(new URL(photo.file, shared)));
}

mkdirSync(new URL('photos/', shared), { recursive: true });

await draw(data.home.photo, 'baked', 'hero');
const [first, ...rest] = data.gallery;
await draw(first.photo, 'cake', 'cake');
for (const { designNo, photo } of rest) {
  const [width, back, cake] = cakes[designNo];
  const picture =
    `<svg xmlns="http://www.w3.org/2000/svg" width="${width}" height="1200">` +
    `<defs>${cakeShades}</defs><rect width="${width}" height="1200" fill="${back}"/>` +
    `<g transform="translate(${width / 2} 600)">${cake()}</g></svg>`;
  await sharp(Buffer.from(picture))
    .webp({ quality: 82 })
    .toFile(fileURLToPath(new URL(photo.file, shared)));
}
for (const [i, item] of data.menu.entries()) {
  let shape = item.type === 'cake' ? 'cupcake' : item.type;
  if (/tart/i.test(item.nameEn)) shape = 'tart';
  if (/roll/i.test(item.nameEn) && item.type === 'cake') shape = 'roll';
  // Two or three, as the alt text speaks of more than one
  const layout = shape === 'roll' ? 'one' : ['two', 'three'][i % 2];
  await draw(item.photo, shape, layout, (i % 5) * 3 - 6);
}
