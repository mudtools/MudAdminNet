/** 后端关键组件（GET /system/about） */
export interface AboutComponent {
  name?: string;
  version?: string;
  /** 组件职责说明（如「认证与授权：JWT + BCrypt」） */
  description?: string;
}

/** 后端服务信息（GET /system/about） */
export interface AboutInfo {
  product?: string;
  version?: string;
  environment?: string;
  machineName?: string;
  frameworkDescription?: string;
  osDescription?: string;
  osArchitecture?: string;
  processArchitecture?: string;
  timeZone?: string;
  /** 进程启动时间（ISO 8601，带 Z） */
  startedAt?: string;
  uptimeSeconds: number;
  /** 服务器当前时间（ISO 8601，带 Z） */
  serverTime: string;
  components: AboutComponent[];
}
