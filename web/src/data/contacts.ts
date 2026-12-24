// PAGE-5: a public demo must not show anyone's real phone number or postcode.
// This is the only place that rule lives.

// Ofcom's numbers for TV and radio drama, checked 22 December 2026
const reserved = [
  /^011[3-8]4960\d{3}$/, // Leeds, Sheffield, Nottingham, Leicester, Bristol, Reading
  /^01[2-6]14960\d{3}$/, // Birmingham, Edinburgh, Glasgow, Liverpool, Manchester
  /^02079460\d{3}$/, // London
  /^01914980\d{3}$/, // Tyneside, Durham, Sunderland
  /^02896496\d{3}$/, // Northern Ireland
  /^02920180\d{3}$/, // Cardiff
  /^01632960\d{3}$/, // no area
  /^07700900\d{3}$/, // mobile
  /^08081570\d{3}$/, // freephone
  /^09098790\d{3}$/, // premium rate
  /^03069990\d{3}$/, // UK-wide
];

// Anything shaped like a UK phone number or postcode inside a sentence. Any kind of
// dash, a minus sign or a slash may stand between the digits
const phoneInText =
  /(?<!\d)(?:(?:\+|00)[\s().\p{Pd}−/]*44[\s().\p{Pd}−/]*(?:0[\s().\p{Pd}−/]*)?|0)(?:\d[\s().\p{Pd}−/]*){8,9}\d(?!\d)/gu;
const postcodeInText = /\b[a-z]{1,2}\d[a-z\d]?\s*\d[abd-hjlnp-uw-z]{2}\b/gi;

// Hidden characters, such as a zero-width space, that could split a number unseen
const hidden = /\p{Default_Ignorable_Code_Point}/gu;

// Two of these in a row would look like a phone number
const slashDate = /(?<!\d)\d{1,2}\/\d{1,2}\/(?:19|20)\d{2}(?!\d)/g;

const isReserved = (digits: string) => reserved.some((range) => range.test(digits));

// No postcode area is ZZ
const isInvented = (postcode: string) => /^ZZ\d[A-Z\d]? ?\d[A-Z]{2}$/i.test(postcode);

const badPhone = (path: string, phone: string) =>
  `${path}: "${phone}" is not a number Ofcom reserves for fiction. Use one such as 01632 960123`;

const badPostcode = (path: string, postcode: string) =>
  `${path}: "${postcode}" could be a real postcode. Use one starting ZZ, such as ZZ1 1ZZ`;

function inText(path: string, value: string): string[] {
  // Turns full-width digits into ordinary ones
  const text = value.normalize('NFKC').replace(hidden, '');
  const phones = (text.replace(slashDate, 'date').match(phoneInText) ?? []).filter(
    (found) => {
      const digits = found.replace(/\D/g, '');
      return !isReserved(
        /^(\+|00)/.test(found) ? digits.replace(/^(00)?440?/, '0') : digits,
      );
    },
  );
  const postcodes = (text.match(postcodeInText) ?? []).filter(
    (found) => !isInvented(found),
  );
  return [
    ...phones.map((found) => badPhone(path, found)),
    ...postcodes.map((found) => badPostcode(path, found)),
  ];
}

/** Checks every piece of text in the data, wherever it is. */
export function contactProblems(value: unknown, path = ''): string[] {
  if (path === '/contact/phone' || path === '/contact/mobile') {
    const phone = String(value);
    const digits = phone.replaceAll(' ', '');
    return /^[\d ]+$/.test(phone) && isReserved(digits) ? [] : [badPhone(path, phone)];
  }
  if (path === '/contact/address/postcode') {
    return isInvented(String(value)) ? [] : [badPostcode(path, String(value))];
  }
  if (typeof value === 'string') return inText(path, value);
  if (typeof value !== 'object' || value === null) return [];
  return Object.entries(value).flatMap(([key, child]) =>
    // Photo file names are made by the program and can hold long runs of digits
    key === 'file' ? [] : contactProblems(child, `${path}/${key}`),
  );
}
