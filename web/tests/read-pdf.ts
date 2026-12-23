// Reads a finished PDF back, the way a search or a copy and paste would
import { getDocument, OPS } from 'pdfjs-dist/legacy/build/pdf.mjs';

type Piece = { text: string; font: string; left: number; right: number };
export type PdfPage = {
  text: string;
  width: number;
  height: number;
  pieces: Piece[];
  // What the page draws with, and the colours of its text
  operations: string[];
  textColours: string[];
};
export type Pdf = { title: string; language: string; tagged: boolean; pages: PdfPage[] };

const tidy = (text: string) => text.replace(/\s+/g, ' ').trim();
const nameOf = new Map(Object.entries(OPS).map(([name, code]) => [code, name]));

export async function readPdf(bytes: Buffer): Promise<Pdf> {
  if (!bytes.length) return { title: '', language: '', tagged: false, pages: [] };
  // Font names are only given when asked for
  const task = getDocument({ data: new Uint8Array(bytes), fontExtraProperties: true });
  const file = await task.promise;
  const pages: PdfPage[] = [];
  for (let number = 1; number <= file.numPages; number++) {
    const page = await file.getPage(number);
    const list = await page.getOperatorList();
    const { items } = await page.getTextContent();
    const drawn = items.flatMap((item) => ('str' in item ? [item] : []));

    const operations = list.fnArray.map((code) => nameOf.get(code) ?? String(code));
    const textColours = new Set<string>();
    let colour = '#000000';
    operations.forEach((name, i) => {
      if (name === 'setFillRGBColor') colour = String(list.argsArray[i]?.[0]);
      if (name === 'showText') textColours.add(colour);
    });

    const [left = 0, bottom = 0, right = 0, top = 0] = page.view;
    pages.push({
      text: tidy(drawn.map((item) => item.str + (item.hasEOL ? ' ' : '')).join('')),
      width: right - left,
      height: top - bottom,
      pieces: drawn
        .filter((item) => item.str.trim())
        .map((item) => ({
          text: item.str,
          font: String(page.commonObjs.get(item.fontName).name),
          left: item.transform[4],
          right: item.transform[4] + item.width,
        })),
      operations: [...new Set(operations)],
      textColours: [...textColours],
    });
  }
  const { info } = (await file.getMetadata()) as { info: Record<string, unknown> };
  // A Map, whatever its types say
  const marks = (await file.getMarkInfo()) as unknown as Map<string, boolean> | null;
  await task.destroy();
  return {
    title: String(info.Title ?? ''),
    language: String(info.Language ?? ''),
    tagged: marks?.get('Marked') === true,
    pages,
  };
}
