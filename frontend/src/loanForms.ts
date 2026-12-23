import { z } from 'zod';
import type { Loan } from './types';

export const loanSchema = z.object({ loanNumber: z.string().min(1).max(30), borrowerFirstName: z.string().min(1).max(100), borrowerLastName: z.string().min(1).max(100), borrowerEmail: z.string().email().max(256), principal: z.coerce.number().positive().max(1_000_000_000), interestRate: z.coerce.number().min(0).max(100), termMonths: z.coerce.number().int().min(1).max(480), propertyAddress: z.string().min(1).max(300) });
export type LoanFormValues = z.infer<typeof loanSchema>;
export function buildUpdateRequest(loan: Loan, value: LoanFormValues) { return { principal: value.principal, interestRate: value.interestRate, termMonths: value.termMonths, propertyAddress: value.propertyAddress, loanStatusId: loan.loanStatusId, rowVersion: loan.rowVersion }; }
export function statusLabel(status: number | string) { return typeof status === 'number' ? ['Pending', 'Processing', 'Retry Scheduled', 'Succeeded', 'Dead Lettered', 'Published'][status] ?? `Status ${status}` : status.replace(/([a-z])([A-Z])/g, '$1 $2'); }
export function createLatestRequestGate() { let generation = 0; return { begin: () => ++generation, isCurrent: (request: number) => request === generation }; }
