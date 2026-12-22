import { randomBytes, randomUUID } from 'node:crypto';

/** Per-run throwaway identity. Generated in memory, never written to disk, never logged. */
export function throwawayUser() {
  const id = randomUUID().slice(0, 8);
  return {
    email: `e2e-${id}@example.test`,
    displayName: `E2E ${id}`,
    // 12+ characters with 5+ distinct ones (the server policy); base64url gives both.
    password: randomBytes(18).toString('base64url'),
  };
}

export const mailpitUrl = () => process.env['E2E_MAILPIT_URL'] ?? 'http://127.0.0.1:8025';

interface MailpitSummary {
  ID: string;
  Subject: string;
  Attachments: number;
}

/** Messages delivered to one recipient, newest first (Mailpit search API). */
export async function messagesTo(email: string): Promise<MailpitSummary[]> {
  const res = await fetch(`${mailpitUrl()}/api/v1/search?query=${encodeURIComponent(`to:${email}`)}`);
  if (!res.ok) throw new Error(`Mailpit search failed: ${res.status}`);
  const body = (await res.json()) as { messages?: MailpitSummary[] };
  return body.messages ?? [];
}

/** Collapses the line breaks and repeated spaces a PDF layout engine introduces. */
export const normalize = (text: string) => text.replace(/\s+/g, ' ').trim();

/** Extracts the text of every page of a PDF (pdf.js, Node build). */
export async function pdfText(bytes: Uint8Array): Promise<{ pages: number; text: string }> {
  const pdfjs = await import('pdfjs-dist/legacy/build/pdf.mjs');
  const doc = await pdfjs.getDocument({ data: bytes, useSystemFonts: true }).promise;
  const parts: string[] = [];
  for (let i = 1; i <= doc.numPages; i++) {
    const page = await doc.getPage(i);
    const content = await page.getTextContent();
    parts.push(content.items.map((it) => ('str' in it ? it.str : '')).join(' '));
  }
  const pages = doc.numPages;
  return { pages, text: normalize(parts.join(' ')) };
}

/** Waits for an account e-mail and returns the path and fragment of its link. */
export async function accountLink(email: string): Promise<string | null> {
  const [newest] = await messagesTo(email);
  if (!newest) return null;
  const res = await fetch(`${mailpitUrl()}/api/v1/message/${newest.ID}`);
  if (!res.ok) throw new Error(`Mailpit message failed: ${res.status}`);
  const { Text } = (await res.json()) as { Text: string };
  const link = /https?:\/\/\S+#token=\S+/.exec(Text)?.[0];
  if (!link) return null;
  const url = new URL(link);
  return `${url.pathname}${url.hash}`;
}
