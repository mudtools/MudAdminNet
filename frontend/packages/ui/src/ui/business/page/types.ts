export interface PageProps {
  title?: string;
  description?: string;
  contentClass?: string;
  /**
   * 根据 content 可见高度自适应
   */
  autoContentHeight?: boolean;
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
