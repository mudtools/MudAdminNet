import { runtime } from '@/runtime';

export interface BizMenu {
  businessAppId?: null | string;
  children?: BizMenu[];
  component?: null | string;
  domain?: null | string;
  hidden?: boolean;
  menuId: string;
  menuName: string;
  menuType: string;
  meta?: {
    activeMenu?: string;
    icon?: string;
    link?: string;
    noCache?: boolean;
    title?: string;
  };
  mobile?: boolean;
  name: string;
  parentId: string;
  path: string;
  query?: null | string;
}

export function getRouters() {
  return runtime.http.get<BizMenu[]>('/system/menu/getRouters');
}
