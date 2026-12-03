/**
 * 共享视图包会自带 antdv 主题样式入口（与组件同包，避免各应用重复引入）：
 * 声明 css 模块，避免 vue-tsc 在缺少 vite/client 类型时报 TS2882。
 */
declare module '*.css';
