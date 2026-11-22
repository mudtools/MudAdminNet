export interface OnlineUser {
  tokenId: string;
  deptName: string;
  userName: string;
  ipaddr: string;
  loginLocation: string;
  browser: string;
  os: string;
  /** 登录时间（后端 long→string 契约：毫秒时间戳字符串） */
  loginTime: number | string;
  deviceType: string;
}
