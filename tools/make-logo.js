// Renders Penumbra's mark, Assets/logo.svg, to logo.png and the icon.
//
//   node tools/make-logo.js      (from the repo root; needs the playwright package)
//
// Every icon size is drawn from the SVG, never downscaled from a larger one: a resampled edge goes
// soft at 16 px. 96 is Explorer's "Large icons", and 72 and 80 are for in-between display scalings.
const { chromium } = require('playwright');
const fs = require('fs');

const assets = 'src/Umbra.Shell/Assets';
const sizes = [16, 20, 24, 32, 40, 48, 64, 72, 80, 96, 128, 256];

(async () => {
  const svg = fs.readFileSync(`${assets}/logo.svg`, 'utf8').replace(/<!--[^]*?-->/g, '');
  const browser = await chromium.launch();
  const draw = async size => {
    const page = await browser.newPage({ viewport: { width: size, height: size } });
    await page.setContent(`<style>*{margin:0}svg{display:block;width:${size}px;height:${size}px}</style>${svg}`);
    const png = await page.screenshot({ omitBackground: true });
    await page.close();
    return png;
  };

  fs.writeFileSync(`${assets}/logo.png`, await draw(1024));

  const frames = [];
  for (const size of sizes) frames.push(await draw(size));
  await browser.close();

  const head = Buffer.alloc(6 + 16 * sizes.length);
  head.writeUInt16LE(1, 2);
  head.writeUInt16LE(sizes.length, 4);
  let offset = head.length;
  sizes.forEach((size, i) => {
    const at = 6 + 16 * i;
    head[at] = head[at + 1] = size % 256;
    head.writeUInt16LE(1, at + 4);
    head.writeUInt16LE(32, at + 6);
    head.writeUInt32LE(frames[i].length, at + 8);
    head.writeUInt32LE(offset, at + 12);
    offset += frames[i].length;
  });
  fs.writeFileSync(`${assets}/umbra.ico`, Buffer.concat([head, ...frames]));
})();
