export interface PageProps {
  title?: string;
  /** 标题图标类名（如 `icon-[lucide--inbox]`）；需在调用方以静态字面量书写以便样式扫描 */
  icon?: string;
  description?: string;
  contentClass?: string;
  /**
   * 根据 content 可见高度自适应
   */
  autoContentHeight?: boolean;
  /** 页头右侧扩展区容器类名 */
  extraClass?: string;
  headerClass?: string;
  footerClass?: string;
  /**
   * 配合 autoContentHeight 的额外高度偏移（px）
   * @default 0
   */
  heightOffset?: number;
  /**
   * 页脚是否固定定位；为 true 时不计入内容高度
   * @default false
   */
  footerFixed?: boolean;
}
