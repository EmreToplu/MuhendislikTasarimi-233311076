// Kılavuz JSON'undan Word belgesi üretir. Kullanım: node build.js girdi.json cikti.docx
const fs = require("fs");
const {
  Document, Packer, Paragraph, TextRun, HeadingLevel, ImageRun, Table, TableRow, TableCell, WidthType,
  ShadingType, BorderStyle, AlignmentType, LevelFormat, PageBreak, Header, Footer, PageNumber,
  TableOfContents, TabStopType, TabStopPosition,
} = require("docx");

const [, , inFile, outFile] = process.argv;
const J = JSON.parse(fs.readFileSync(inFile, "utf8"));
const FONT = "Calibri";
const ORANGE = "EA580C";
const GREY = "57534E";
const CW = 9638; // A4, 2 cm kenar

function runs(text, base = {}) {
  // **kalın** işaretlerini ayırır
  const out = [];
  const parts = String(text).split(/(\*\*[^*]+\*\*)/g);
  for (const p of parts) {
    if (!p) continue;
    if (p.startsWith("**") && p.endsWith("**")) out.push(new TextRun({ text: p.slice(2, -2), bold: true, font: FONT, ...base }));
    else out.push(new TextRun({ text: p, font: FONT, ...base }));
  }
  return out;
}

let h1 = 0, h2 = 0, h3 = 0, fig = 0;
const body = [];
let stepRef = 0;
const numberingConfigs = [{
  reference: "madde",
  levels: [{ level: 0, format: LevelFormat.BULLET, text: "•", alignment: AlignmentType.LEFT,
    style: { paragraph: { indent: { left: 540, hanging: 270 } } } }],
}];

function cell(text, width, head) {
  return new TableCell({
    width: { size: width, type: WidthType.DXA },
    shading: head ? { fill: "FFF7ED", type: ShadingType.CLEAR, color: "auto" } : undefined,
    margins: { top: 60, bottom: 60, left: 100, right: 100 },
    children: String(text).split("\n").map((t) => new Paragraph({ spacing: { after: 40 }, children: runs(t, { size: 19, bold: head ? true : undefined }) })),
  });
}

function box(kind, text) {
  const isWarn = kind === "warn";
  const color = isWarn ? "DC2626" : "0284C7";
  return new Paragraph({
    spacing: { before: 120, after: 160 },
    indent: { left: 120 },
    shading: { fill: isWarn ? "FEF2F2" : "F0F9FF", type: ShadingType.CLEAR, color: "auto" },
    border: { left: { style: BorderStyle.SINGLE, size: 18, color, space: 8 } },
    children: [new TextRun({ text: isWarn ? "Dikkat. " : "Not. ", bold: true, color, font: FONT }), ...runs(text)],
  });
}

for (const b of J.blocks) {
  switch (b.t) {
    case "h1":
      h1++; h2 = 0; h3 = 0;
      body.push(new Paragraph({ heading: HeadingLevel.HEADING_1, pageBreakBefore: true, children: [new TextRun({ text: `${h1}. ${b.x}`, font: FONT })] }));
      break;
    case "h2":
      h2++; h3 = 0;
      body.push(new Paragraph({ heading: HeadingLevel.HEADING_2, children: [new TextRun({ text: `${h1}.${h2}. ${b.x}`, font: FONT })] }));
      break;
    case "h3":
      h3++;
      body.push(new Paragraph({ heading: HeadingLevel.HEADING_3, children: [new TextRun({ text: `${h1}.${h2}.${h3}. ${b.x}`, font: FONT })] }));
      break;
    case "p":
      body.push(new Paragraph({ spacing: { after: 120, line: 288 }, children: runs(b.x) }));
      break;
    case "steps": {
      stepRef++;
      const ref = "adim" + stepRef;
      numberingConfigs.push({ reference: ref, levels: [{ level: 0, format: LevelFormat.DECIMAL, text: "%1.", alignment: AlignmentType.LEFT,
        style: { paragraph: { indent: { left: 540, hanging: 360 } }, run: { bold: true, color: ORANGE } } }] });
      for (const s of b.x) body.push(new Paragraph({ numbering: { reference: ref, level: 0 }, spacing: { after: 80, line: 276 }, children: runs(s) }));
      body.push(new Paragraph({ spacing: { after: 60 }, children: [] }));
      break;
    }
    case "bul":
      for (const s of b.x) body.push(new Paragraph({ numbering: { reference: "madde", level: 0 }, spacing: { after: 60, line: 276 }, children: runs(s) }));
      body.push(new Paragraph({ spacing: { after: 60 }, children: [] }));
      break;
    case "note": case "warn":
      body.push(box(b.t, b.x));
      break;
    case "img": {
      fig++;
      const data = fs.readFileSync(b.file);
      const wpx = Math.round(b.wcm * 37.8), hpx = Math.round(wpx * b.h / b.w);
      body.push(new Paragraph({ alignment: AlignmentType.CENTER, keepNext: true, spacing: { before: 120, after: 40 },
        children: [new ImageRun({ type: "png", data, transformation: { width: wpx, height: hpx },
          altText: { title: b.cap, description: b.cap, name: "sekil" + fig } })] }));
      body.push(new Paragraph({ alignment: AlignmentType.CENTER, spacing: { after: 200 },
        children: [new TextRun({ text: `Şekil ${fig}. `, bold: true, size: 18, color: GREY, font: FONT }), new TextRun({ text: b.cap, size: 18, color: GREY, font: FONT })] }));
      break;
    }
    case "table": {
      const n = b.head.length;
      const ws = b.w && b.w.length === n ? b.w : Array(n).fill(1);
      const sum = ws.reduce((a, c) => a + c, 0);
      const cols = ws.map((x) => Math.floor(CW * x / sum));
      cols[n - 1] += CW - cols.reduce((a, c) => a + c, 0);
      body.push(new Table({
        width: { size: CW, type: WidthType.DXA }, columnWidths: cols,
        rows: [new TableRow({ tableHeader: true, children: b.head.map((h, i) => cell(h, cols[i], true)) }),
               ...b.rows.map((r) => new TableRow({ cantSplit: true, children: r.map((c, i) => cell(c, cols[i], false)) }))],
      }));
      body.push(new Paragraph({ spacing: { after: 160 }, children: [] }));
      break;
    }
    case "pb":
      body.push(new Paragraph({ children: [new PageBreak()] }));
      break;
  }
}

const cover = [
  new Paragraph({ spacing: { before: 2400, after: 200 }, children: [new TextRun({ text: "Selçuk Üniversitesi", font: FONT, size: 28, color: GREY })] }),
  new Paragraph({ spacing: { after: 120 }, children: [new TextRun({ text: "Sınav Değerlendirme Sistemi", font: FONT, size: 56, bold: true })] }),
  new Paragraph({ spacing: { after: 600 }, border: { bottom: { style: BorderStyle.SINGLE, size: 12, color: ORANGE, space: 6 } },
    children: [new TextRun({ text: J.title, font: FONT, size: 40, color: ORANGE, bold: true })] }),
  new Paragraph({ spacing: { after: 120 }, children: [new TextRun({ text: J.subtitle, font: FONT, size: 24 })] }),
  new Paragraph({ spacing: { before: 2400, after: 60 }, children: [new TextRun({ text: "Sürüm: " + J.version, font: FONT, size: 22, color: GREY })] }),
  new Paragraph({ spacing: { after: 60 }, children: [new TextRun({ text: "Tarih: " + J.date, font: FONT, size: 22, color: GREY })] }),
  new Paragraph({ spacing: { after: 60 }, children: [new TextRun({ text: "Hazırlayan: Emre Toplu", font: FONT, size: 22, color: GREY })] }),
  new Paragraph({ children: [new PageBreak()] }),
  new Paragraph({ spacing: { after: 200 }, children: [new TextRun({ text: "İçindekiler", font: FONT, size: 32, bold: true })] }),
  new TableOfContents("İçindekiler", { hyperlink: true, headingStyleRange: "1-2" }),
];

const doc = new Document({
  creator: "Emre Toplu", title: J.title, description: J.subtitle,
  features: { updateFields: true },
  styles: {
    default: { document: { run: { font: FONT, size: 22 } } },
    paragraphStyles: [
      { id: "Heading1", name: "Heading 1", basedOn: "Normal", next: "Normal", quickFormat: true,
        run: { font: FONT, size: 34, bold: true, color: "1C1917" }, paragraph: { spacing: { before: 120, after: 200 }, keepNext: true, outlineLevel: 0 } },
      { id: "Heading2", name: "Heading 2", basedOn: "Normal", next: "Normal", quickFormat: true,
        run: { font: FONT, size: 27, bold: true, color: ORANGE }, paragraph: { spacing: { before: 300, after: 120 }, keepNext: true, outlineLevel: 1 } },
      { id: "Heading3", name: "Heading 3", basedOn: "Normal", next: "Normal", quickFormat: true,
        run: { font: FONT, size: 23, bold: true, color: "44403C" }, paragraph: { spacing: { before: 220, after: 100 }, keepNext: true, outlineLevel: 2 } },
    ],
  },
  numbering: { config: numberingConfigs },
  sections: [{
    properties: { page: { size: { width: 11906, height: 16838 }, margin: { top: 1134, bottom: 1134, left: 1134, right: 1134 } }, titlePage: true },
    headers: { default: new Header({ children: [new Paragraph({ alignment: AlignmentType.RIGHT,
      children: [new TextRun({ text: "Sınav Değerlendirme Sistemi · " + J.title, font: FONT, size: 16, color: GREY })] })] }) },
    footers: { default: new Footer({ children: [new Paragraph({ alignment: AlignmentType.CENTER,
      children: [new TextRun({ children: ["Sayfa ", PageNumber.CURRENT, " / ", PageNumber.TOTAL_PAGES], font: FONT, size: 16, color: GREY })] })] }) },
    children: [...cover, ...body],
  }],
});

Packer.toBuffer(doc).then((buf) => { fs.writeFileSync(outFile, buf); console.log("yazıldı", outFile, "şekil", fig); });
