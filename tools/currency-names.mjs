// Writes the localised currency names from the Unicode CLDR data that ships with Node.
//
//   node tools/currency-names.mjs            refresh English and German
//   node tools/currency-names.mjs fr pt-BR   add or refresh other languages
//
// English goes into CurrencyNames.resx, the fallback; every other language gets its own file.

import { readFileSync, writeFileSync } from 'node:fs';

const root = new URL('../', import.meta.url);
const catalog = readFileSync(new URL('Models/CurrencyCatalog.Data.cs', root), 'utf8');
const codes = [...catalog.matchAll(/new\("([A-Z]{3})"/g)].map(m => m[1]);

const escape = s => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
const header = (name, value) => `  <resheader name="${name}"><value>${value}</value></resheader>`;
const winforms = 'System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089';

const languages = process.argv.length > 2 ? process.argv.slice(2) : ['en', 'de'];
for (const language of languages) {
    const names = new Intl.DisplayNames(language, { type: 'currency' });
    // CLDR writes the years of a withdrawn currency with an em dash in English: "(1964—2022)".
    const rows = codes.map(code =>
        `  <data name="${code}" xml:space="preserve"><value>${escape(names.of(code).replace('—', '–'))}</value></data>`);

    const file = `Resources/Strings/CurrencyNames${language === 'en' ? '' : `.${language}`}.resx`;
    writeFileSync(new URL(file, root), [
        '<?xml version="1.0" encoding="utf-8"?>',
        '<!-- Written by tools/currency-names.mjs from Unicode CLDR data. -->',
        '<root>',
        header('resmimetype', 'text/microsoft-resx'),
        header('version', '2.0'),
        header('reader', `System.Resources.ResXResourceReader, ${winforms}`),
        header('writer', `System.Resources.ResXResourceWriter, ${winforms}`),
        ...rows,
        '</root>',
        '',
    ].join('\n'));
    console.log(`${file}: ${rows.length} names`);
}
