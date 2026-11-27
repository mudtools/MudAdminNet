export interface HttpResponse<T = any> {
  code: number;
  data: T;
  errorCode?: string;
  msg: string;
}
