/**
 * 测试专用最小 Node 环境声明。
 *
 * 管理端应用运行时不依赖 Node，但该用例需要读取仓库 docs/contracts 共享夹具做双端对照；
 * 这里只补测试用到的三个符号，不引入全局 Node 类型。
 */

declare module 'node:fs' {
  export function readFileSync(path: string, encoding: 'utf8'): string;
}

declare module 'node:path' {
  export function resolve(...segments: string[]): string;
}

declare const process: { cwd(): string };
