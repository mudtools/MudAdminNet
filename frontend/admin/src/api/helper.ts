import { runtime } from '@/runtime';
import { buildExportRequestConfig } from '@mud/contracts/http';

export { ContentTypeEnum } from '@mud/contracts/http';

export function commonExport(url: string, data: Record<string, any>) {
  return runtime.http.post<Blob>(url, {}, buildExportRequestConfig(data));
}
