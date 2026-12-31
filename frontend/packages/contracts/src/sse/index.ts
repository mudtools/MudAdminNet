/**
 * 字典变更帧负载（`event: dict-changed`）。
 * `types` 为空数组表示全量刷新（缓存被重置）；`version` 为字符串规避 long 精度问题。
 */
export interface DictChangedMessage {
  types: string[];
  version: string;
}

export interface SSEMessage<T = unknown> {
  data?: T;
  message: string;
  messageId: string;
  path?: string;
  source: 'backend' | 'llm' | 'notice' | 'workflow';
  timestamp: number;
  title?: string;
  type: 'llm' | 'message' | 'notice';
}
