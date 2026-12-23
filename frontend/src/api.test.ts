import { describe, expect, it } from 'vitest';
import { AxiosError } from 'axios';
import { mapApiError } from './api';

describe('API error mapping', () => {
  it('preserves ProblemDetails, field errors, and correlation ID for conflicts', () => {
    const error = new AxiosError('Conflict');
    error.response = { data: { title: 'Concurrency conflict', detail: 'Reload the loan.', errors: { rowVersion: ['stale'] } }, status: 409, statusText: 'Conflict', headers: { 'x-correlation-id': 'demo-correlation' }, config: {} as never };
    expect(mapApiError(error)).toMatchObject({ status: 409, title: 'Concurrency conflict', correlationId: 'demo-correlation', fields: { rowVersion: ['stale'] } });
  });
  it('maps gateway downstream failures as unavailable', () => {
    const error = new AxiosError('Bad Gateway');
    error.response = { data: {}, status: 502, statusText: 'Bad Gateway', headers: {}, config: {} as never };
    expect(mapApiError(error)).toMatchObject({ status: 502, title: 'Downstream service unavailable' });
  });
  it('maps network failures', () => {
    expect(mapApiError(new AxiosError('Network Error'))).toMatchObject({ title: 'Network request failed' });
  });
});
