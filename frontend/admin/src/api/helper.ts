import { alovaInstance } from '@/utils/http';
import { buildExportRequestConfig } from '@mud/contracts/http';

export { ContentTypeEnum } from '@mud/contracts/http';

export function commonExport(url: string, data: Record<string, any>) {
  return alovaInstance.post<Blob>(url, {}, buildExportRequestConfig(data));
}
