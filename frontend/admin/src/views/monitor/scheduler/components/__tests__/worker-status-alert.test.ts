import { flushPromises, mount } from '@vue/test-utils';

import { Alert, Button } from 'antdv-next';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import WorkerStatusAlert from '../worker-status-alert.vue';

const api = vi.hoisted(() => ({ jobInstances: vi.fn() }));

vi.mock('@/api/monitor/job', () => ({ jobInstances: api.jobInstances }));

// 启动引导在 Alert 的具名插槽 #description 中：shallowMount 的 stub 不渲染具名插槽，须真实挂载

const offlineWorker = {
  current: false,
  instanceId: 'w-1',
  lastHeartbeatAt: '2026-12-07T10:00:00+08:00',
  online: false,
  role: 'worker',
};

beforeEach(() => {
  vi.clearAllMocks();
  vi.stubGlobal('navigator', {
    clipboard: { writeText: vi.fn().mockResolvedValue(undefined) },
  });
});

describe('执行端状态告警', () => {
  it('offline 态渲染 warning 并展示最后心跳时间', async () => {
    api.jobInstances.mockResolvedValue([
      offlineWorker,
      {
        current: true,
        instanceId: 'api-manager',
        lastHeartbeatAt: '2026-12-07T11:00:00+08:00',
        online: true,
        role: 'api',
      },
    ]);

    const wrapper = mount(WorkerStatusAlert, {
      props: { status: 'offline' },
    });
    await flushPromises();

    const alert = wrapper.findComponent(Alert);
    expect(alert.props('type')).toBe('warning');
    expect(alert.props('message')).toContain('已失联');
    expect(alert.props('message')).toContain('最后心跳');
    // 最后心跳只取 worker 角色（管理端自身心跳更晚也不得混入）
    expect(alert.props('message')).not.toContain('11:00');
  });

  it('offline 态查询实例失败时降级为无时间文案', async () => {
    api.jobInstances.mockRejectedValue(new Error('registry unavailable'));

    const wrapper = mount(WorkerStatusAlert, {
      props: { status: 'offline' },
    });
    await flushPromises();

    expect(wrapper.findComponent(Alert).props('message')).toBe(
      '调度执行端（JobWorker）已失联，定时任务暂停执行',
    );
  });

  it('noRecord 态渲染 error 并提供可复制的启动命令', async () => {
    const wrapper = mount(WorkerStatusAlert, {
      props: { status: 'noRecord' },
    });
    await flushPromises();

    const alert = wrapper.findComponent(Alert);
    expect(alert.props('type')).toBe('error');
    expect(alert.props('message')).toContain('未发现调度执行端');
    expect(wrapper.text()).toContain(
      'dotnet run --project hosts/MudAdmin.JobWorker',
    );
    expect(wrapper.text()).toContain(
      'dotnet run --project hosts/MudAdmin.AppHost',
    );

    // antd Button 对两字标签自动插入空格（"复 制"），匹配前去空白
    const copyButton = wrapper
      .findAllComponents(Button)
      .find((button) => button.text().replace(/\s+/g, '').includes('复制'));
    expect(copyButton).toBeDefined();

    await copyButton?.vm.$emit('click');
    await flushPromises();

    expect(navigator.clipboard.writeText).toHaveBeenCalledWith(
      'dotnet run --project hosts/MudAdmin.JobWorker',
    );
  });

  it('点击「查看实例」透传 viewInstances 事件', async () => {
    const wrapper = mount(WorkerStatusAlert, {
      props: { status: 'offline' },
    });
    await flushPromises();

    const viewButton = wrapper
      .findAllComponents(Button)
      .find((button) => button.text().includes('查看实例'));
    expect(viewButton).toBeDefined();

    await viewButton?.vm.$emit('click');

    expect(wrapper.emitted('viewInstances')).toHaveLength(1);
  });

  it('undetectable 态为 info 且不渲染启动引导（防误报）', async () => {
    const wrapper = mount(WorkerStatusAlert, {
      props: { status: 'undetectable' },
    });
    await flushPromises();

    const alert = wrapper.findComponent(Alert);
    expect(alert.props('type')).toBe('info');
    expect(alert.props('message')).toContain('无法跨进程检测执行端');
    // 单机注册表拿不到跨进程事实：不得出现"失联/未启动"结论与启动命令
    expect(wrapper.text()).not.toContain('已失联');
    expect(wrapper.text()).not.toContain('dotnet run');
    expect(wrapper.findAllComponents(Button)).toHaveLength(0);
  });
});
