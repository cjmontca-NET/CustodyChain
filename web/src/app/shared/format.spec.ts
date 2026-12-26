import { formatBytes, shorten } from './format';

describe('formatBytes', () => {
  it.each([
    [0, '0 B'],
    [1023, '1023 B'],
    [1024, '1.0 KB'],
    [1536, '1.5 KB'],
    [5 * 1024 * 1024, '5.0 MB'],
    [3 * 1024 ** 3, '3.0 GB'],
  ])('%d bytes is %s', (bytes, expected) => {
    expect(formatBytes(bytes)).toBe(expected);
  });
});

describe('shorten', () => {
  it('keeps short values whole', () => {
    expect(shorten('0xabc')).toBe('0xabc');
  });

  it('keeps the start and the end of a long hash', () => {
    const hash = '0x' + 'ab'.repeat(32);
    expect(shorten(hash, 10, 6)).toBe('0xabababab…ababab');
  });
});
