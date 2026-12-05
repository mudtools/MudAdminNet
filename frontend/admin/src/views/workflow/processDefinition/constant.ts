export const activityStatusOptions = [
  {
    label: 'pages.workflow.processDefinition.active',
    value: 1,
    color: 'success',
    enumName: 'Active',
  },
  {
    label: 'pages.workflow.processDefinition.suspend',
    value: 0,
    color: 'error',
    enumName: 'Suspended',
  },
] as const;

export const ActivityStatusEnum = {
  Active: 1,
  Suspended: 0,
};

export const publishStatusOptions = [
  {
    label: 'pages.workflow.processDefinition.published',
    value: 1,
    color: 'success',
  },
  {
    label: 'pages.workflow.processDefinition.unpublished',
    value: 0,
    color: 'warning',
  },
  {
    label: 'pages.workflow.processDefinition.invalid',
    value: 9,
    color: 'error',
  },
];
