export interface OnlineUser {
  tokenId: string;
  /** 设备实例标识；旧会话未上报时为空，此时只能按令牌识别 */
  deviceId: null | string;
  /** 是否当前请求所在会话（同账号且同设备标识，或缺设备标识时同令牌） */
  isCurrent: boolean;
  deptName: string;
  userName: string;
  /** 客户端标识 */
  clientKey: null | string;
  ipaddr: string;
  loginLocation: string;
  browser: string;
  os: string;
  /** 登录时间（后端 long→string 契约：毫秒时间戳字符串） */
  loginTime: number | string;
  deviceType: string;
}
