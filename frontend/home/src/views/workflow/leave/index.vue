<script setup lang="ts">
import { Page, SearchForm } from '@mud/ui/business';
import { LeaveApplicationsView } from '@mud/workflow/views';
import { Button } from 'antdv-next';

defineOptions({ name: 'BizLeaveApplications' });

const fields = [{ label: '申请编号', name: 'applyCode' }];

function handleSubmit(
  values: Record<string, any>,
  draft: Record<string, any>,
  search: () => void,
) {
  draft.applyCode = values.applyCode ?? '';
  search();
}
</script>

<template>
  <Page title="请假申请">
    <LeaveApplicationsView>
      <template #filters="{ canCreate, draft, openCreate, reset, search }">
        <SearchForm
          :fields="fields"
          :keyword="false"
          @reset="reset"
          @submit="handleSubmit($event, draft, search)"
        >
          <template #toolbar>
            <Button v-if="canCreate" type="primary" @click="openCreate">
              发起请假
            </Button>
          </template>
        </SearchForm>
      </template>
    </LeaveApplicationsView>
  </Page>
</template>
