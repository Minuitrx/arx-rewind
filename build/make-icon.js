// Fabrique assets/arx-rewind.ico depuis assets/icon.svg. Utilise Playwright.
const { chromium } = require('playwright');
const fs = require('fs'), path = require('path');
(async () => {
  const root = path.join(__dirname, '..', 'assets');
  const svg = fs.readFileSync(path.join(root, 'icon.svg'), 'utf8');
  // Aux petites tailles, le signe est agrandi et épaissi pour rester lisible.
  const small = `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256"><rect width="256" height="256" rx="48" fill="#000"/>
    <path d="M 92.6 49.6 A 86 86 0 1 1 42.2 122.5" fill="none" stroke="#F2EFEA" stroke-width="24" stroke-linecap="round"/>
    <circle cx="67.2" cy="67.2" r="34" fill="#FF5A1F"/></svg>`;
  const browser = await chromium.launch();
  const images = [];
  for (const size of [16, 20, 24, 32, 40, 48, 64, 128, 256]) {
    const page = await browser.newPage({ viewport: { width: size, height: size }, deviceScaleFactor: 1 });
    await page.setContent(`<style>*{margin:0}svg{display:block;width:${size}px;height:${size}px}</style>${size <= 32 ? small : svg}`);
    images.push({ size, data: await page.screenshot({ omitBackground: true }) });
    await page.close();
  }
  await browser.close();
  const header = Buffer.alloc(6 + 16 * images.length);
  header.writeUInt16LE(1, 2);
  header.writeUInt16LE(images.length, 4);
  let offset = header.length;
  images.forEach(({ size, data }, i) => {
    const e = 6 + 16 * i;
    header.writeUInt8(size % 256, e);
    header.writeUInt8(size % 256, e + 1);
    header.writeUInt16LE(1, e + 4);
    header.writeUInt16LE(32, e + 6);
    header.writeUInt32LE(data.length, e + 8);
    header.writeUInt32LE(offset, e + 12);
    offset += data.length;
  });
  fs.writeFileSync(path.join(root, 'arx-rewind.ico'), Buffer.concat([header, ...images.map(i => i.data)]));
})();
