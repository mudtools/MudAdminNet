import assert from 'node:assert/strict';
import test from 'node:test';

import { checkApiDrift } from './check-api-drift.mjs';

const source = [
  "runtime.http.get('/fixture/get');",
  "runtime.http.post('/fixture/post', {});",
  "runtime.http.put('/fixture/put', {});",
  "runtime.http.delete('/fixture/delete');",
  "runtime.http.get('/fixture/missing');",
  "runtime.http.stream('/fixture/stream');",
  "alovaInstance.get('/fixture/legacy-get');",
  "client.post('/fixture/legacy-post', {});",
].join('\n');

const baseline = {
  operations: {
    'GET /fixture/get': {},
    'POST /fixture/post': {},
    'PUT /fixture/put': {},
    'DELETE /fixture/delete': {},
    'GET /fixture/legacy-get': {},
    'POST /fixture/legacy-post': {},
  },
};

test('识别 runtime.http 与既有客户端，并忽略非 HTTP 方法', () => {
  const { calls, unknown } = checkApiDrift(
    [{ file: 'fixture.ts', text: source }],
    baseline,
  );

  assert.deepEqual(
    calls.map((call) => call.key),
    [
      'GET /fixture/get',
      'POST /fixture/post',
      'PUT /fixture/put',
      'DELETE /fixture/delete',
      'GET /fixture/missing',
      'GET /fixture/legacy-get',
      'POST /fixture/legacy-post',
    ],
  );
  assert.deepEqual(
    unknown.map((call) => call.key),
    ['GET /fixture/missing'],
  );
});
