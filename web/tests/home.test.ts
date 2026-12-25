import { experimental_AstroContainer as AstroContainer } from 'astro/container';
import { expect, test } from 'vitest';
import Home from '../src/pages/index.astro';

test('the home page says its language and name', async () => {
  const container = await AstroContainer.create();
  const html = await container.renderToString(Home, { partial: false });

  expect(html).toContain('<html lang="en-GB">');
  expect(html).toContain('<title>Rose &amp; Steam</title>');
});
