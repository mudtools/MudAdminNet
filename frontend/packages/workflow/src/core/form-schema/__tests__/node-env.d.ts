/**
 * 测试专用最小 Node 环境声明。
 *
 * 核心包运行时不依赖 Node，但单测需要从仓库 docs/contracts 读取共享夹具做双端对照；
 * 这里只补测试用到的三个符号，不引入 @types/node 依赖。
 */

declare module 'node:fs' {
  export function readFileSync(path: string, encoding: 'utf8'): string;
}

declare module 'node:path' {
  export function resolve(...segments: string[]): string;
}

declare const process: { cwd(): string };
