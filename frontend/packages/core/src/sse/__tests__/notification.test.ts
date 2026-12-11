import type { ID } from '@mud/contracts';

import { describe, expect, it } from 'vitest';

import {
  createLocalNotificationId,
  mergeNotificationItems,
} from '../notification';

interface Item {
  date: string;
  id: ID;
}

describe('mergeNotificationItems', () => {
  it('按 id 去重（数字与字符串视为同一条并跳过后到项）', () => {
    const current: Item[] = [{ date: '2026-11-21 10:00:00', id: 42 }];
    const merged = mergeNotificationItems(current, [
      { date: '2026-11-21 10:00:00', id: '42' },
      { date: '2026-11-21 11:00:00', id: 43 },
    ]);

    expect(merged.map((item) => item.id)).toEqual([43, 42]);
  });

  it('未落库消息（本地唯一 ID）不会被去重丢弃', () => {
    const first = createLocalNotificationId();
    const second = createLocalNotificationId();

    const merged = mergeNotificationItems<Item>(
      [],
      [
        { date: '2026-11-21 10:00:00', id: first },
        { date: '2026-11-21 10:00:01', id: second },
      ],
    );

    expect(merged).toHaveLength(2);
    expect(first).not.toBe(second);
  });

  it('空增量保持原引用（避免无谓重排）', () => {
    const current: Item[] = [{ date: '2026-11-21 10:00:00', id: 1 }];

    expect(mergeNotificationItems(current, [])).toBe(current);
  });
});

describe('createLocalNotificationId', () => {
  it('连续调用不重复', () => {
    const ids = new Set(
      Array.from({ length: 50 }, () => createLocalNotificationId()),
    );

    expect(ids.size).toBe(50);
  });
});
