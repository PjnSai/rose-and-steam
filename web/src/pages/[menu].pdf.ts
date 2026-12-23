// The menu to download. An empty menu has no file
import type { APIRoute, GetStaticPaths } from 'astro';
import { site } from '../data/load.ts';
import { MENU_PDF } from '../data/menu.ts';
import { menuPdf } from '../print/menu-pdf.ts';

export const getStaticPaths = (() =>
  site.menu.length
    ? [{ params: { menu: MENU_PDF.replace(/\.pdf$/, '') } }]
    : []) satisfies GetStaticPaths;

export const GET: APIRoute = async () =>
  new Response(new Uint8Array((await menuPdf()) ?? []), {
    headers: { 'Content-Type': 'application/pdf' },
  });
