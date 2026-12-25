// The gallery's stand-in cakes, one drawing for each design number after the first.
// Each is drawn around (0, 0), 900 wide at most, on a picture 1200 tall.

const oval = (x, y, rx, ry, fill) =>
  `<ellipse cx="${x}" cy="${y}" rx="${rx}" ry="${ry}" fill="${fill}"/>`;
const line = (d, stroke, width) =>
  `<path d="${d}" stroke="${stroke}" stroke-width="${width}" stroke-linecap="round" stroke-linejoin="round" fill="none"/>`;
const at = (x, y, inner, scale = 1, turn = 0) =>
  `<g transform="translate(${x.toFixed(1)} ${y.toFixed(1)}) rotate(${turn}) scale(${scale})">${inner}</g>`;
const times = (count, make) => Array.from({ length: count }, (_, i) => make(i)).join('');

export const cakeShades =
  // Laid over a tier's flat colour, to make it look round
  `<linearGradient id="round"><stop offset="0" stop-color="#000" stop-opacity="0.2"/>` +
  `<stop offset="0.3" stop-color="#fff" stop-opacity="0.28"/>` +
  `<stop offset="0.6" stop-color="#fff" stop-opacity="0"/>` +
  `<stop offset="1" stop-color="#000" stop-opacity="0.26"/></linearGradient>` +
  `<radialGradient id="shine" cx="0.35" cy="0.3" r="0.8">` +
  `<stop offset="0" stop-color="#fff" stop-opacity="0.65"/>` +
  `<stop offset="0.4" stop-color="#fff" stop-opacity="0"/>` +
  `<stop offset="1" stop-color="#000" stop-opacity="0.3"/></radialGradient>`;

// How far the top of a tier is tipped towards us
const tip = 0.24;

const plate = (y, rx, fill = '#ffffff') =>
  oval(0, y + 26, rx * 1.3, rx * 0.32, 'rgba(60,40,30,0.16)') +
  oval(0, y + 8, rx * 1.22, rx * 0.3, '#cfc8c0') +
  oval(0, y, rx * 1.22, rx * 0.3, fill);

/** A round tier whose top is centred on (0, y) */
function tier(y, rx, height, colour, top = colour) {
  const ry = rx * tip;
  const body = `M${-rx} ${y} L${-rx} ${y + height} A${rx} ${ry} 0 0 0 ${rx} ${y + height} L${rx} ${y}Z`;
  return (
    `<path d="${body}" fill="${colour}"/><path d="${body}" fill="url(#round)"/>` +
    oval(0, y, rx, ry, top) +
    `<ellipse cx="0" cy="${y}" rx="${rx}" ry="${ry}" fill="none" stroke="rgba(255,255,255,0.5)" stroke-width="4"/>`
  );
}

/** Icing over the top that runs down the front */
function drip(y, rx, colour, most = 90) {
  const ry = rx * tip;
  const drops = 13;
  const wide = (rx * 2) / drops;
  const edge = (x) => y + ry * Math.sqrt(Math.max(0, 1 - (x / rx) ** 2));
  let path = `M${-rx} ${y}`;
  for (let i = 0; i < drops; i++) {
    const x = -rx + i * wide;
    const low =
      edge(x + wide / 2) + most * (0.35 + 0.65 * Math.abs(Math.sin(i * 2.3 + 1)));
    path +=
      ` L${x} ${edge(x) + 14} L${x + wide * 0.14} ${low - 16}` +
      ` Q${x + wide * 0.45} ${low + 18} ${x + wide * 0.76} ${low - 16}` +
      ` L${x + wide * 0.86} ${edge(x + wide) + 14}`;
  }
  return `<path d="${path} L${rx} ${y}Z" fill="${colour}"/>` + oval(0, y, rx, ry, colour);
}

/** Things set out in a ring, the ones at the back drawn first */
function ring(count, y, rx, make, from = 0) {
  return Array.from({ length: count }, (_, i) => {
    const angle = ((i + from) / count) * Math.PI * 2;
    return { x: Math.cos(angle) * rx, y: y + Math.sin(angle) * rx * tip, i };
  })
    .sort((one, other) => one.y - other.y)
    .map((spot) => at(spot.x, spot.y, make(spot.i)))
    .join('');
}

/** Along the front of a tier only */
const front = (count, y, rx, make) =>
  times(count, (i) => {
    const angle = Math.PI * (1 - (i + 0.5) / count);
    return at(Math.cos(angle) * rx, y + Math.sin(angle) * rx * tip, make(i));
  });

const ball = (r, colour) => oval(0, 0, r, r, colour) + oval(0, 0, r, r, 'url(#shine)');
const beads = (y, rx, r, colour) =>
  front(Math.round((rx * 1.6) / r), y, rx, () => ball(r, colour));

const strawberry = (size = 1) =>
  at(
    0,
    0,
    `<path d="M-34 -18 C-36 -44 36 -44 34 -18 C32 14 10 38 0 44 C-10 38 -32 14 -34 -18Z" fill="#d8202f"/>` +
      `<path d="M-34 -18 C-36 -44 36 -44 34 -18 C32 14 10 38 0 44 C-10 38 -32 14 -34 -18Z" fill="url(#shine)"/>` +
      [
        [-16, -14],
        [2, -8],
        [18, -16],
        [-8, 8],
        [10, 10],
        [0, 26],
      ]
        .map(([x, y]) => oval(x, y, 2.4, 4, '#ffe08a'))
        .join('') +
      `<path d="M0 -34 L-26 -44 L-12 -30 L-20 -18 L0 -28 L20 -18 L12 -30 L26 -44Z" fill="#3f8f3a"/>`,
    size,
  );
const slice = (rind, flesh, pale) =>
  oval(0, 0, 46, 46, rind) +
  oval(0, 0, 39, 39, pale) +
  times(8, (i) =>
    at(0, 0, `<path d="M0 -5 L-12 -32 Q0 -40 12 -32Z" fill="${flesh}"/>`, 1, i * 45),
  );
const orange = () => slice('#ef8a17', '#f9a93a', '#fff0cf');
const lemon = () => slice('#f2c91d', '#fbe36a', '#fffbe0');
const kiwi = () =>
  oval(0, 0, 44, 44, '#7a5a2e') +
  oval(0, 0, 40, 40, '#8dbf3f') +
  oval(0, 0, 14, 14, '#eef4cf') +
  times(12, (i) => at(0, 0, oval(0, -21, 2.6, 5, '#23301a'), 1, i * 30));
const mango = (turn) =>
  at(
    0,
    0,
    `<rect x="-32" y="-26" width="64" height="52" rx="12" fill="#f7a823"/>` +
      `<rect x="-32" y="-26" width="64" height="24" rx="12" fill="#ffc95a"/>`,
    1,
    turn,
  );
const cherry = () =>
  line('M0 -24 C6 -60 22 -78 40 -88', '#5b7a2c', 5) + ball(28, '#8f0f24');

const rose = (dark, mid, pale) =>
  oval(0, 0, 58, 54, dark) +
  oval(-20, 10, 38, 36, mid) +
  oval(20, 10, 38, 36, mid) +
  oval(0, -16, 38, 34, mid) +
  oval(0, 0, 30, 28, pale) +
  line('M-14 4 C-14 -16 16 -16 14 4 C12 18 -6 16 -6 4 C-6 -4 6 -4 6 4', dark, 5);
const petals = (count, long, wide, colour, middle, r) =>
  times(count, (i) =>
    at(0, 0, oval(0, -long * 0.62, wide, long * 0.45, colour), 1, (i * 360) / count),
  ) + oval(0, 0, r, r, middle);
const daisy = () => petals(11, 44, 9, '#ffffff', '#f2b90f', 14);
const sunflower = () => petals(16, 74, 13, '#f6b40e', '#5a3216', 30);
const leaf = (turn, colour = '#4f8a4b') =>
  at(
    0,
    0,
    `<path d="M0 0 C22 -26 60 -26 84 0 C60 22 22 22 0 0Z" fill="${colour}"/>`,
    1,
    turn,
  );

const swirl = (colour, shade) =>
  oval(0, 10, 46, 24, shade) +
  oval(0, 0, 44, 24, colour) +
  oval(0, -16, 33, 19, shade) +
  oval(0, -20, 32, 18, colour) +
  oval(0, -34, 19, 12, shade) +
  `<path d="M-17 -38 Q-4 -66 4 -72 Q8 -52 17 -38 Q0 -26 -17 -38Z" fill="${colour}"/>`;
const macaron = (colour) =>
  `<rect x="-46" y="-30" width="92" height="30" rx="20" fill="${colour}"/>` +
  `<rect x="-42" y="-6" width="84" height="14" rx="6" fill="#fff4e6"/>` +
  `<rect x="-46" y="4" width="92" height="28" rx="18" fill="${colour}"/>` +
  `<rect x="-46" y="-30" width="92" height="62" rx="20" fill="url(#shine)" opacity="0.5"/>`;
const star = (r, colour) =>
  `<path d="M${Array.from({ length: 10 }, (_, i) => {
    const far = i % 2 ? r * 0.45 : r;
    const angle = (i * Math.PI) / 5 - Math.PI / 2;
    return `${(Math.cos(angle) * far).toFixed(1)} ${(Math.sin(angle) * far).toFixed(1)}`;
  }).join(
    ' L',
  )}Z" fill="${colour}" stroke="${colour}" stroke-width="6" stroke-linejoin="round"/>`;
const cloud = () =>
  oval(-30, 6, 34, 26, '#fff') +
  oval(30, 8, 36, 26, '#fff') +
  oval(0, -10, 38, 34, '#fff');
const balloon = (colour) =>
  line('M0 60 C-10 110 12 150 0 210', '#8a8a8a', 4) +
  `<path d="M-10 70 L10 70 L0 54Z" fill="${colour}"/>` +
  oval(0, 0, 50, 60, colour) +
  oval(0, 0, 50, 60, 'url(#shine)');

const pastel = ['#f7a6b8', '#fbd36b', '#8fd0c1', '#9db9ee', '#c9a5e6'];

/** A square cake seen from the front, its top tipped towards us */
const box = (y, half, height, colour, top) =>
  `<path d="M${-half} ${y} L${half} ${y} L${half} ${y + height} L${-half} ${y + height}Z" fill="${colour}"/>` +
  `<path d="M${-half} ${y} L${half} ${y} L${half} ${y + height} L${-half} ${y + height}Z" fill="url(#round)"/>` +
  `<path d="M${-half} ${y} L${-half * 0.78} ${y - half * 0.52} L${half * 0.78} ${y - half * 0.52} L${half} ${y}Z" fill="${top}"/>`;

const heart = (fill) =>
  `<path d="M0 190 C-90 130 -330 60 -300 -70 C-280 -170 -90 -180 0 -80 C90 -180 280 -170 300 -70 C330 60 90 130 0 190Z" fill="${fill}"/>`;
// Points along the edge of the heart, for its piped roses
const heartEdge = [
  [-60, -112],
  [-140, -140],
  [-225, -132],
  [-280, -80],
  [60, -112],
  [140, -140],
  [225, -132],
  [280, -80],
  [-286, -10],
  [286, -10],
  [-236, 54],
  [236, 54],
  [-160, 104],
  [160, 104],
  [-78, 148],
  [78, 148],
  [0, 186],
];

/** The drawings by design number: the picture's width, its background, the cake */
export const cakes = {
  2: [
    960,
    '#f3e4e6',
    () =>
      plate(250, 300) +
      tier(-130, 300, 380, '#f2b3c1', '#f8ccd6') +
      beads(250, 300, 17, '#fff') +
      at(-150, -140, leaf(200)) +
      at(150, -140, leaf(-20)) +
      ring(7, -165, 165, () => rose('#b3294f', '#d75377', '#f0a3b6')) +
      at(0, -190, rose('#b3294f', '#d75377', '#f0a3b6'), 1.2),
  ],
  3: [
    960,
    '#e7e2da',
    () =>
      plate(260, 290) +
      tier(-120, 290, 380, '#5a3320', '#6b3f29') +
      drip(-120, 290, '#fbf6ee', 120) +
      ring(10, -150, 215, (i) => ball(i % 2 ? 40 : 32, i % 2 ? '#c98f3b' : '#3b1f13')),
  ],
  4: [
    960,
    '#fdf3dc',
    () =>
      plate(280, 290) +
      tier(-60, 290, 340, '#9fd0ee', '#bfe1f5') +
      times(6, (i) =>
        line(
          `M${-190 + i * 24} -70 A${190 - i * 24} ${230 - i * 24} 0 0 1 ${190 - i * 24} -70`,
          ['#e4574f', '#f29a3e', '#f7d34b', '#6fbf73', '#5a9be0', '#9a75cf'][i],
          25,
        ),
      ) +
      at(-150, -70, cloud(), 1.5) +
      at(150, -70, cloud(), 1.5) +
      at(-150, 130, cloud(), 0.9) +
      at(20, 200, cloud(), 0.9) +
      at(170, 120, cloud(), 0.9),
  ],
  5: [
    960,
    '#e3e8e1',
    () =>
      plate(360, 300) +
      tier(60, 300, 300, '#fbf8f3', '#ffffff') +
      tier(-250, 190, 310, '#fbf8f3', '#ffffff') +
      beads(360, 300, 15, '#f3c9d2') +
      beads(62, 200, 13, '#f3c9d2') +
      at(-60, -275, leaf(190)) +
      at(70, -275, leaf(-15)) +
      ring(5, -285, 100, () => rose('#e58ea3', '#f3b4c2', '#fde1e7')) +
      at(-190, 80, leaf(160)) +
      at(-215, 60, rose('#e58ea3', '#f3b4c2', '#fde1e7'), 1.1) +
      at(-140, 105, rose('#d8708a', '#ec9cb0', '#fbd3dc'), 1) +
      at(215, 250, leaf(20)) +
      at(180, 270, rose('#e58ea3', '#f3b4c2', '#fde1e7'), 1.1),
  ],
  6: [
    1200,
    '#eef0e4',
    () =>
      plate(210, 360) +
      tier(-60, 360, 270, '#f9d9dc', '#fdeeee') +
      ring(14, -80, 300, () => strawberry(1.25)) +
      ring(8, -80, 170, () => strawberry(1.25)) +
      at(0, -90, strawberry(1.5)),
  ],
  7: [
    960,
    '#efe3d6',
    () =>
      plate(270, 260) +
      tier(-190, 260, 460, '#fff7ea', '#fffaf2') +
      drip(-190, 260, '#4a2818', 200) +
      ring(8, -225, 175, () => strawberry(1.35)) +
      at(0, -260, strawberry(1.6)),
  ],
  8: [
    960,
    '#dfe9f3',
    () =>
      plate(260, 300) +
      tier(-90, 300, 350, '#fbdc72', '#fde89d') +
      [
        [-215, 60, 38, 0],
        [-105, 160, 48, 2],
        [10, 60, 44, 3],
        [120, 190, 36, 4],
        [210, 70, 42, 0],
      ]
        .map(([x, y, r, i]) => at(x, y, star(r, pastel[i])))
        .join('') +
      line('M-120 -100 L-120 -250 M0 -90 L0 -330 M120 -100 L120 -250', '#ffffff', 9) +
      at(-120, -270, star(62, '#f7879d')) +
      at(0, -350, star(80, '#5a9be0')) +
      at(120, -270, star(62, '#6fbf9a')),
  ],
  9: [
    1200,
    '#e5efe9',
    () =>
      plate(200, 350) +
      tier(-90, 350, 290, '#fff8e6', '#fffdf4') +
      beads(200, 350, 19, '#fff') +
      ring(16, -115, 270, (i) => mango(i * 37)) +
      ring(9, -130, 150, (i) => mango(i * 53)) +
      at(0, -150, mango(20)) +
      at(-30, -185, leaf(-70, '#5fa35a'), 0.8) +
      at(10, -185, leaf(-20, '#5fa35a'), 0.8),
  ],
  10: [
    1200,
    '#f5efe3',
    () =>
      oval(0, 270, 430, 60, 'rgba(60,40,30,0.18)') +
      box(-60, 330, 310, '#b9d8b0', '#d0e6c8') +
      times(9, (i) => at(-300 + i * 75, 238, ball(20, '#fff'))) +
      [
        [-190, -150, 1.2],
        [-60, -180, 1.4],
        [90, -160, 1.3],
        [200, -120, 1.1],
        [-110, -95, 1.2],
        [30, -90, 1.3],
        [-240, 30, 1],
        [-150, 110, 1.2],
        [0, 60, 1],
        [130, 130, 1.3],
        [240, 40, 1.1],
      ]
        .map(([x, y, scale]) => at(x, y, daisy(), scale))
        .join(''),
  ],
  11: [
    960,
    '#ece7e2',
    () =>
      plate(350, 300, '#e9d9b0') +
      tier(80, 300, 270, '#3d2216', '#4b2b1c') +
      tier(-210, 185, 290, '#3d2216', '#4b2b1c') +
      drip(-210, 185, '#d2a24c', 90) +
      beads(350, 300, 16, '#d9ab55') +
      ring(5, -245, 100, (i) =>
        ball([44, 30, 38, 26, 34][i], i % 2 ? '#f0d79b' : '#c9963d'),
      ) +
      [
        [-240, 90, 34],
        [-185, 118, 26],
        [-225, 150, 20],
        [205, 260, 32],
        [150, 290, 24],
        [225, 210, 20],
      ]
        .map(([x, y, r]) => at(x, y, ball(r, '#d9ab55')))
        .join(''),
  ],
  12: [
    1200,
    '#e9e3ee',
    () =>
      oval(0, 200, 460, 60, 'rgba(60,40,30,0.18)') +
      box(0, 400, 200, '#fdf4e4', '#ffffff') +
      times(11, (i) => at(-360 + i * 72, 172, swirl('#ffffff', '#ece3d6'), 0.7)) +
      times(5, (i) =>
        at(-250 + i * 125, -160, [kiwi, orange, strawberry][i % 3](), 1.15),
      ) +
      times(6, (i) =>
        at(-300 + i * 120, -90, [orange, strawberry, kiwi][i % 3](), 1.25),
      ) +
      times(6, (i) => at(-325 + i * 130, -15, [strawberry, kiwi, orange][i % 3](), 1.3)),
  ],
  13: [
    960,
    '#f1e9df',
    () =>
      plate(360, 300) +
      tier(90, 300, 270, '#efe3f3', '#f8f1fa') +
      tier(-190, 190, 280, '#efe3f3', '#f8f1fa') +
      ring(16, 78, 245, (i) =>
        ball(i % 2 ? 26 : 34, ['#c8243f', '#3b2f6b', '#8c1d4a'][i % 3]),
      ) +
      tier(-190, 190, 262, '#efe3f3', '#f8f1fa') +
      ring(9, -215, 125, (i) =>
        ball(i % 2 ? 30 : 38, ['#3b2f6b', '#c8243f', '#8c1d4a'][i % 3]),
      ) +
      at(0, -250, ball(42, '#c8243f')),
  ],
  14: [
    960,
    '#fbe9e4',
    () =>
      plate(330, 280) +
      at(-150, -250, balloon('#ef6f6c'), 1.15, -12) +
      at(0, -340, balloon('#f6c445'), 1.25) +
      at(150, -250, balloon('#56a3d9'), 1.15, 12) +
      tier(30, 280, 300, '#ffffff', '#fffdfa') +
      times(26, (i) =>
        at(
          -240 + ((i * 97) % 480),
          120 + ((i * 61) % 200),
          `<rect x="-14" y="-5" width="28" height="10" rx="5" fill="${pastel[i % 5]}"/>`,
          1,
          i * 47,
        ),
      ) +
      beads(330, 280, 17, '#f6c445'),
  ],
  15: [
    1200,
    '#e6edf0',
    () =>
      oval(0, 330, 360, 60, 'rgba(60,40,30,0.18)') +
      times(30, (i) => at(0, 160 - i * 5, heart(i > 28 ? '#f6d3dc' : '#e59db0'), 1.15)) +
      heartEdge
        .map(([x, y]) =>
          at(x * 1.13, y * 1.13 + 10, rose('#c13b5f', '#e0708d', '#f6b9c8'), 0.75),
        )
        .join('') +
      at(0, 0, daisy(), 1.3) +
      at(-90, -10, daisy(), 1) +
      at(90, -10, daisy(), 1),
  ],
  16: [
    1200,
    '#f6eee6',
    () =>
      plate(230, 330) +
      tier(-80, 330, 310, '#d9ecc0', '#ecf6dc') +
      front(7, 100, 300, () => at(0, 0, kiwi(), 1.35)) +
      ring(11, -100, 250, (i) => (i % 2 ? kiwi() : lemon())) +
      at(0, -110, kiwi(), 1.7),
  ],
  17: [
    960,
    '#e9dcd3',
    () =>
      plate(280, 270) +
      tier(-110, 270, 390, '#7b4a30', '#8a573a') +
      times(9, (i) =>
        line(`M${-250 + i * 62} -20 L${-250 + i * 62} 290`, 'rgba(50,25,12,0.35)', 7),
      ) +
      `<path d="M-150 -110 L-110 -400 L-40 -110Z M-30 -120 L30 -450 L90 -120Z M80 -110 L150 -370 L190 -110Z" fill="#3a1f12"/>` +
      at(-170, -110, macaron('#e58fa5'), 1.1, -14) +
      at(165, -100, macaron('#9fc79a'), 1.1, 12) +
      at(-60, -90, macaron('#e9c46a'), 1.15) +
      at(60, -75, macaron('#b79ad6'), 1.15, -6) +
      [-125, 0, 120].map((x) => at(x, -55, ball(26, '#c21f45'))).join(''),
  ],
  18: [
    1200,
    '#dfe6ee',
    () =>
      plate(230, 320) +
      tier(-120, 320, 350, '#f9c9a4', '#fcdcc3') +
      front(12, 240, 318, () => at(0, 0, leaf(-90, '#6b9d62'), 0.6)) +
      front(9, 215, 318, (i) => (i % 2 ? daisy() : ball(24, '#4a3b8f'))) +
      ring(12, -140, 235, (i) =>
        i % 3 ? ball(32, ['#c8243f', '#4a3b8f'][i % 2]) : daisy(),
      ) +
      at(0, -150, daisy(), 1.6),
  ],
  19: [
    960,
    '#eef3da',
    () =>
      plate(350, 290) +
      tier(80, 290, 270, '#c6ebe0', '#dcf4ed') +
      tier(-190, 180, 270, '#fbd0dc', '#fde3ea') +
      times(9, (i) => at(-240 + i * 60, 200 + (i % 2) * 75, ball(22, pastel[i % 5]))) +
      times(5, (i) =>
        at(-125 + i * 62, -40 + (i % 2) * 65, ball(18, pastel[(i + 2) % 5])),
      ) +
      beads(82, 192, 14, '#fff') +
      beads(350, 290, 16, '#fff') +
      line('M0 -200 L0 -330', '#ffffff', 10) +
      at(0, -370, star(85, '#fbd36b')),
  ],
  20: [
    1200,
    '#f2f0e2',
    () =>
      plate(220, 330) +
      tier(-90, 330, 310, '#cbbce6', '#e0d6f2') +
      times(4, (i) =>
        line(
          `M-326 ${10 + i * 62} A330 ${330 * tip} 0 0 0 326 ${10 + i * 62}`,
          '#b7a4dc',
          9,
        ),
      ) +
      ring(18, -105, 265, (i) => ball(30, i % 2 ? '#34407f' : '#4a5aa6')) +
      ring(12, -112, 175, (i) => ball(32, i % 2 ? '#4a5aa6' : '#2a3369')) +
      ring(6, -122, 80, () => ball(34, '#3b4890')),
  ],
  21: [
    960,
    '#dcd9e4',
    () =>
      plate(420, 290) +
      tier(210, 290, 210, '#ffffff') +
      tier(-20, 205, 230, '#ffffff') +
      tier(-250, 125, 230, '#ffffff') +
      beads(420, 290, 13, '#e6dfd2') +
      beads(210, 208, 12, '#e6dfd2') +
      beads(-20, 128, 10, '#e6dfd2') +
      [
        [-30, -275, 1],
        [45, -265, 0.9],
        [85, -190, 0.8],
        [70, -100, 0.9],
        [125, -30, 1],
        [170, 50, 0.9],
        [120, 125, 1],
        [190, 185, 1.1],
        [235, 270, 1],
        [170, 330, 1.05],
      ]
        .map(([x, y, scale], i) =>
          at(
            x,
            y,
            leaf(i * 67) +
              (i % 2
                ? rose('#d9b98f', '#efd9b8', '#fff3df')
                : rose('#8e1f36', '#b33a53', '#dc8093')),
            scale,
          ),
        )
        .join(''),
  ],
  22: [
    1200,
    '#e4ebe4',
    () =>
      oval(0, 200, 430, 60, 'rgba(60,40,30,0.18)') +
      `<rect x="-270" y="-130" width="650" height="310" rx="150" fill="#5b3420"/>` +
      `<rect x="-270" y="-130" width="650" height="310" rx="150" fill="url(#round)" opacity="0.5"/>` +
      times(6, (i) =>
        line(
          `M${-120 + (i % 3) * 20} ${-85 + i * 44} L${300 - (i % 2) * 60} ${-85 + i * 44}`,
          '#3d2114',
          9,
        ),
      ) +
      oval(-250, 25, 125, 155, '#8a5a3a') +
      line(
        'M-250 25 C-225 0 -200 40 -232 66 C-275 92 -322 48 -312 -8 C-298 -76 -218 -88 -180 -40 C-146 10 -160 98 -224 126',
        '#fff2df',
        24,
      ) +
      at(20, -130, leaf(200)) +
      at(90, -130, leaf(-20)) +
      [
        [0, -150, 34, '#c8243f'],
        [58, -165, 36, '#c8243f'],
        [115, -148, 32, '#8c1d4a'],
        [32, -120, 28, '#c8243f'],
        [88, -118, 28, '#c8243f'],
      ]
        .map(([x, y, r, colour]) => at(x, y, ball(r, colour)))
        .join('') +
      times(14, (i) => oval(-60 + i * 30, -95 + ((i * 53) % 60), 5, 5, '#fff')),
  ],
  23: [
    960,
    '#f0e6ea',
    () =>
      plate(260, 290) +
      tier(-110, 290, 370, '#6a3b26', '#ffffff') +
      tier(-110, 290, 100, '#fffaf3', '#ffffff') +
      tier(-110, 290, 0, '#fff', '#fffdf9') +
      `<path d="M-290 100 A290 70 0 0 0 290 100 L290 170 A290 70 0 0 1 -290 170Z" fill="#fffaf3"/>` +
      ring(9, -130, 215, () => swirl('#ffffff', '#e9dfd4') + at(0, -62, cherry())),
  ],
  24: [
    960,
    '#dcebe8',
    () =>
      oval(0, 380, 330, 50, 'rgba(60,40,30,0.18)') +
      oval(-215, -215, 105, 105, '#a9713f') +
      oval(215, -215, 105, 105, '#a9713f') +
      oval(-215, -215, 62, 62, '#eac9a1') +
      oval(215, -215, 62, 62, '#eac9a1') +
      oval(0, 50, 340, 320, '#bd8450') +
      oval(0, 50, 340, 320, 'url(#shine)') +
      oval(0, 150, 160, 125, '#f0d6b4') +
      oval(-125, -5, 26, 32, '#2c1a10') +
      oval(125, -5, 26, 32, '#2c1a10') +
      oval(-118, -15, 8, 9, '#fff') +
      oval(132, -15, 8, 9, '#fff') +
      oval(0, 95, 46, 32, '#2c1a10') +
      line(
        'M0 125 L0 165 M-60 170 C-45 210 -10 205 0 168 C10 205 45 210 60 170',
        '#2c1a10',
        10,
      ) +
      oval(-215, 110, 42, 28, '#eda1a1') +
      oval(215, 110, 42, 28, '#eda1a1'),
  ],
  25: [
    1200,
    '#e2e4ee',
    () =>
      plate(230, 300) +
      tier(-130, 300, 360, '#fff3a8', '#fffbdc') +
      drip(-130, 300, '#ffffff', 110) +
      ring(8, -160, 215, () => at(0, 0, lemon(), 1.25)) +
      at(0, -175, swirl('#ffffff', '#ebe6cf'), 1.5) +
      at(-70, -165, leaf(200, '#5fa35a'), 0.7) +
      at(70, -165, leaf(-20, '#5fa35a'), 0.7),
  ],
  26: [
    960,
    '#e8eed9',
    () =>
      plate(420, 285) +
      tier(210, 285, 210, '#fff1ee', '#ffffff') +
      ring(16, 205, 240, () => strawberry(0.95)) +
      tier(-15, 195, 215, '#fff1ee', '#ffffff') +
      ring(12, -20, 155, () => strawberry(0.85)) +
      tier(-230, 110, 210, '#fff1ee', '#ffffff') +
      ring(6, -245, 65, () => strawberry(0.95)) +
      at(0, -285, strawberry(1.25)),
  ],
  27: [
    960,
    '#d9e4ec',
    () =>
      plate(290, 260) +
      tier(-170, 260, 460, '#fffdf8', '#ffffff') +
      front(6, 235, 262, () => at(0, 0, orange(), 1.05)) +
      at(-150, -190, leaf(170)) +
      at(150, -190, leaf(10)) +
      at(-60, -260, leaf(-120)) +
      at(-125, -210, sunflower(), 1.15) +
      at(120, -215, sunflower(), 1.15) +
      at(0, -270, sunflower(), 1.25) +
      at(0, -165, sunflower(), 1.05),
  ],
};
