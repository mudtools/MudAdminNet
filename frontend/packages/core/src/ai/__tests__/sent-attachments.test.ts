import { describe, expect, it } from 'vitest';

import { useSentAttachmentUrls } from '../sent-attachments.js';

describe('useSentAttachmentUrls', () => {
  it('只缓存同时具备 ossId 与 url 的附件', () => {
    const store = useSentAttachmentUrls();
    store.remember([
      { ossId: '1', url: 'https://a.com/1.png' },
      { ossId: '2' },
      { url: 'https://a.com/3.png' },
    ]);

    expect(store.urlOf('1')).toBe('https://a.com/1.png');
    expect(store.urlOf('2')).toBeUndefined();
    expect(Object.keys(store.urls.value)).toEqual(['1']);
  });

  it('多次记录累加，clear 后清空', () => {
    const store = useSentAttachmentUrls();
    store.remember([{ ossId: '1', url: 'https://a.com/1.png' }]);
    store.remember([{ ossId: '2', url: 'https://a.com/2.png' }]);
    expect(store.urlOf('1')).toBe('https://a.com/1.png');
    expect(store.urlOf('2')).toBe('https://a.com/2.png');

    store.clear();
    expect(store.urlOf('1')).toBeUndefined();
    expect(store.urlOf('2')).toBeUndefined();
  });
});
