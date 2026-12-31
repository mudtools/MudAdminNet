import { effectScope } from 'vue';

import { describe, expect, it } from 'vitest';

import { useAsyncGuard } from '../async-guard.js';

describe('异步请求守卫', () => {
  it('只认可最新序号，旧请求结果自动失效', () => {
    const scope = effectScope();
    const guard = scope.run(() => useAsyncGuard());
    if (!guard) throw new Error('守卫未初始化');

    const first = guard.next();
    expect(guard.isCurrent(first)).toBe(true);
    const second = guard.next();
    expect(guard.isCurrent(first)).toBe(false);
    expect(guard.isCurrent(second)).toBe(true);
  });

  it('作用域销毁后所有在途序号失效', () => {
    const scope = effectScope();
    const guard = scope.run(() => useAsyncGuard());
    if (!guard) throw new Error('守卫未初始化');
    const token = guard.next();

    scope.stop();

    expect(guard.disposed).toBe(true);
    expect(guard.isCurrent(token)).toBe(false);
    expect(guard.isCurrent(guard.next())).toBe(false);
  });

  it('作用域外调用不抛错，可手动释放', () => {
    const guard = useAsyncGuard();
    const token = guard.next();
    expect(guard.isCurrent(token)).toBe(true);
    guard.dispose();
    expect(guard.disposed).toBe(true);
    expect(guard.isCurrent(token)).toBe(false);
  });
});
