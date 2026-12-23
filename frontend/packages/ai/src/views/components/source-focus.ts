/** 引用/分段定位信息：绝对字符区间 + 页内坐标（均为可选，缺失时只展示不定位） */
export interface SourceChunkFocus {
  endPosition?: null | number;
  page?: null | number;
  startPosition?: null | number;
  /** 页内纵坐标（pt，左上原点 y 向下）；PDF 定位查看器按此画框 */
  top?: null | number;
  /** 页内横坐标（pt） */
  left?: null | number;
}
