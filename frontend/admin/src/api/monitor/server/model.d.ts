/** 运行时信息（GET /monitor/server/info） */
export interface ServerRuntimeInfo {
  machineName?: string;
  frameworkDescription?: string;
  osDescription?: string;
  osArchitecture?: string;
  processArchitecture?: string;
  timeZone?: string;
  uptimeSeconds: number;
}

/** 进程资源占用 */
export interface ServerProcessInfo {
  workingSetBytes: number;
  privateMemoryBytes: number;
  managedHeapBytes: number;
  threadCount: number;
  handleCount: number;
}

/** CPU 占用 */
export interface ServerCpuInfo {
  processorCount: number;
  averageUsagePercent: number;
  totalProcessorTimeSeconds: number;
}

/** 磁盘挂载点 */
export interface ServerDiskInfo {
  name?: string;
  driveType?: string;
  format?: string;
  totalBytes: number;
  freeBytes: number;
  usedPercent: number;
}

/** 依赖健康摘要 */
export interface ServerDependencyInfo {
  name?: string;
  status?:
    'Degraded' | 'Healthy' | 'Timeout' | 'Unhealthy' | 'Unknown' | string;
  description?: string;
  durationMs: number;
}

/** 服务节点运行信息 */
export interface ServerInfo {
  runtime: ServerRuntimeInfo;
  process: ServerProcessInfo;
  cpu: ServerCpuInfo;
  disks: ServerDiskInfo[];
  dependencies: ServerDependencyInfo[];
  collectedAt: string;
}
