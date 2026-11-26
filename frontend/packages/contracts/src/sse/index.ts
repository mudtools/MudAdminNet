export interface SSEMessage<T = any> {
  data?: T;
  message: string;
  messageId: string;
  path?: string;
  source: 'backend' | 'llm' | 'notice' | 'workflow';
  timestamp: number;
  title?: string;
  type: 'llm' | 'message' | 'notice';
}
