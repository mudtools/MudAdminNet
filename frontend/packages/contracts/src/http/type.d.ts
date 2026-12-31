export interface HttpResponse<T = unknown> {
  code: number;
  data: T;
  errorCode?: string;
  msg: string;
}
