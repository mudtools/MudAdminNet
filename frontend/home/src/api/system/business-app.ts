import { runtime } from '@/runtime';

export interface BusinessAppEntry {
  component?: string;
  menuId: string;
  menuName?: string;
  mobile: boolean;
  path?: string;
  queryParam?: string;
}

export interface BusinessApp {
  code?: string;
  description?: string;
  entry?: BusinessAppEntry;
  id?: string;
  name?: string;
  status?: string;
}

export function myBusinessApps() {
  return runtime.http.get<BusinessApp[]>('/system/business-app/my');
}
