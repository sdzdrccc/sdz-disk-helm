// 由 Assets/app-icon.svg 生成多帧 Windows 图标 app.ico。
// 用法: node tools/build-icon.mjs [--png <输出目录>]
// 依赖: sharp（本机已在 F:\zxc\node_modules 提供；缺失时按提示安装）
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { createRequire } from 'node:module';

const require = createRequire(import.meta.url);
let sharp;
try {
    sharp = require('sharp');
} catch {
    console.error('缺少 sharp。任选其一后重试：\n  npm i -g sharp\n  或在有 sharp 的目录（如 F:\\zxc）运行本脚本');
    process.exit(1);
}

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const svgPath = path.join(root, 'src', 'SdzDiskHelm.App', 'Assets', 'app-icon.svg');
const icoPath = path.join(root, 'src', 'SdzDiskHelm.App', 'Assets', 'app.ico');
const VIEW = 256; // SVG viewBox 边长
const SIZES = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256];

const pngDirArg = process.argv.indexOf('--png');
const pngDir = pngDirArg > -1 ? path.resolve(process.argv[pngDirArg + 1]) : null;
if (pngDir) fs.mkdirSync(pngDir, { recursive: true });

const svg = fs.readFileSync(svgPath);

// 每个尺寸按目标像素直接光栅化（density 反算），避免先大后小的二次重采样造成发虚。
const frames = [];
for (const size of SIZES) {
    const density = (72 * size) / VIEW;
    let png = await sharp(svg, { density }).png().toBuffer();
    const meta = await sharp(png).metadata();
    if (meta.width !== size || meta.height !== size) {
        png = await sharp(png).resize(size, size, { kernel: 'lanczos3' }).png().toBuffer();
    }
    frames.push({ size, data: png });
    if (pngDir) fs.writeFileSync(path.join(pngDir, `app-${size}.png`), png);
}

// ICO 容器：ICONDIR + ICONDIRENTRY×N + PNG 帧（Vista 起支持 PNG 压缩帧）
const count = frames.length;
const header = Buffer.alloc(6);
header.writeUInt16LE(0, 0); // reserved
header.writeUInt16LE(1, 2); // type = icon
header.writeUInt16LE(count, 4);

const entries = Buffer.alloc(16 * count);
let offset = 6 + 16 * count;
frames.forEach(({ size, data }, i) => {
    const at = i * 16;
    entries.writeUInt8(size >= 256 ? 0 : size, at); // 256 记为 0
    entries.writeUInt8(size >= 256 ? 0 : size, at + 1);
    entries.writeUInt8(0, at + 2); // 调色板数
    entries.writeUInt8(0, at + 3); // 保留
    entries.writeUInt16LE(1, at + 4); // planes
    entries.writeUInt16LE(32, at + 6); // bpp
    entries.writeUInt32LE(data.length, at + 8);
    entries.writeUInt32LE(offset, at + 12);
    offset += data.length;
});

const ico = Buffer.concat([header, entries, ...frames.map((f) => f.data)]);
fs.writeFileSync(icoPath, ico);

console.log(`已生成 ${path.relative(root, icoPath)}（${(ico.length / 1024).toFixed(1)} KB）`);
for (const { size, data } of frames) {
    console.log(`  ${String(size).padStart(3)} px  ${String(data.length).padStart(6)} B`);
}
