export interface DictData {
  createBy: string;
  createTime: string;
  cssClass: string;
  default: boolean;
  dictCode: number;
  dictLabel: string;
  dictSort: number;
  dictType: string;
  dictValue: string;
  isDefault: string;
  listClass: string;
  remark: string;
  status: string;
  updateBy?: any;
  updateTime?: any;
}

/** 用户角色（`/system/user/getInfo` 返回的简化角色结构）。 */
export interface UserInfoRole {
  dataScope?: string;
  flag?: boolean;
  roleId?: number | string;
  roleKey?: string;
  roleName?: string;
  roleSort?: number;
  status?: string;
  superAdmin?: boolean;
}

/**
 * 用户基本信息（`/system/user/getInfo` 的 `user`）。
 * 只声明三端实际读取的字段；后端未下发的字段保持可选，避免各端各写一套。
 */
export interface UserInfoProfile {
  avatar?: string;
  avatarUrl?: string;
  createTime?: string;
  deptId?: number | string;
  deptName?: string;
  email?: string;
  gender?: string;
  loginDate?: string;
  loginIp?: string;
  managerName?: string;
  nickName?: string;
  phoneNumber?: string;
  realName?: string;
  remark?: string;
  roles?: UserInfoRole[];
  sex?: string;
  status?: string;
  userId: number | string;
  userName: string;
  userType?: string;
}

/** 当前登录用户信息（`/system/user/getInfo`），三端共用同一契约。 */
export interface UserInfoResponse {
  permissions?: string[];
  roles?: string[];
  user: UserInfoProfile;
}

export interface NotificationItem {
  id: number | string;
  avatar: string;
  date: string;
  isRead?: boolean;
  message: string;
  title: string;
  type: string;
  /** 跳转链接，可以是路由路径或完整 URL */
  link?: string;
  query?: Record<string, any>;
  state?: Record<string, any>;
  /** 业务字段 */
  [key: string]: any;
}
