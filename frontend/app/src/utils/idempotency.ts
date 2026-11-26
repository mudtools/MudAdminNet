let sequence = 0;

export function createIdempotencyKey() {
  if (typeof crypto !== 'undefined' && 'randomUUID' in crypto) {
    return crypto.randomUUID();
  }
  sequence += 1;
  return `mud-app-${Date.now().toString(36)}-${sequence.toString(36)}`;
}
