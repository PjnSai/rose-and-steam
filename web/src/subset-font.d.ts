// subset-font ships no types. Only what is used here
declare module 'subset-font' {
  export default function subsetFont(
    font: Buffer,
    text: string,
    options: {
      targetFormat: 'woff2' | 'sfnt';
      preserveNameIds?: number[];
      keepAllGlyphs?: boolean;
    },
  ): Promise<Buffer>;
}
