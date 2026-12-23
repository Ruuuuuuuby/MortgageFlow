import { describe, expect, it } from 'vitest';
import { buildUpdateRequest, createLatestRequestGate, loanSchema, statusLabel } from './loanForms';
import type { Loan } from './types';

const valid = { loanNumber: 'MF-TEST-1', borrowerFirstName: 'Riley', borrowerLastName: 'Fiction', borrowerEmail: 'riley@example.test', principal: 300000, interestRate: 6, termMonths: 360, propertyAddress: '1 Demo Lane' };
const loan: Loan = { id: 7, loanNumber: valid.loanNumber, borrowerId: 2, borrowerName: 'Riley Fiction', borrowerEmail: valid.borrowerEmail, loanStatusId: 1, status: 'Pending', principal: valid.principal, interestRate: valid.interestRate, termMonths: valid.termMonths, propertyAddress: valid.propertyAddress, createdAtUtc: '', updatedAtUtc: '', rowVersion: 'AAAAAAAB9sE=' };

describe('loan form and concurrency', () => {
  it('accepts valid input and rejects invalid email, amount, and term', () => {
    expect(loanSchema.safeParse(valid).success).toBe(true);
    expect(loanSchema.safeParse({ ...valid, borrowerEmail: 'nope', principal: 0, termMonths: 0 }).success).toBe(false);
  });
  it('carries the latest RowVersion into the update request', () => {
    expect(buildUpdateRequest(loan, valid).rowVersion).toBe(loan.rowVersion);
  });
});

it('maps integration and outbox statuses to readable labels', () => {
  expect(statusLabel(4)).toBe('Dead Lettered');
  expect(statusLabel('RetryScheduled')).toBe('Retry Scheduled');
  expect(statusLabel('Published')).toBe('Published');
});

it('prevents an older simulator response from replacing a newer request result', () => {
  const gate = createLatestRequestGate(); const older = gate.begin(); const newer = gate.begin();
  expect(gate.isCurrent(older)).toBe(false); expect(gate.isCurrent(newer)).toBe(true);
});
