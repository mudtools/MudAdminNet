/**
 * 请求序号守卫：快速切换参数/重复打开时丢弃过期的异步结果。
 */
export function useLatestRequest() {
  let seq = 0;

  function begin(): number {
    return ++seq;
  }

  function isLatest(token: number): boolean {
    return token === seq;
  }

  /** 递增序号使当前在途请求全部过期（关闭/卸载时调用） */
  function invalidate(): void {
    seq++;
  }

  return { begin, invalidate, isLatest };
}
