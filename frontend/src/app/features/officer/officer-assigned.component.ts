import { Component, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatSelectModule } from '@angular/material/select';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ApiService } from '../../core/api.service';
import {
  apiErrorMessage,
  CLAIM_STATUSES,
  claimTypeLabel,
  formatDate,
  money,
  myr,
  priorityTone,
  statusLabel,
  statusTone,
  timeAgo,
  titleCase,
} from '../../core/format';
import { ClaimSummary, PagedResult } from '../../core/models';

@Component({
  selector: 'app-officer-assigned',
  imports: [
    RouterLink,
    ReactiveFormsModule,
    MatButtonModule,
    MatIconModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatPaginatorModule,
  ],
  template: `
    <div class="page">
      <div class="page-header">
        <div>
          <div class="eyebrow">Claims officer portal</div>
          <h1>My assigned claims</h1>
          <p>Claims you have picked up or received from a Claims Manager.</p>
        </div>
        <div class="page-actions">
          <a mat-stroked-button routerLink="/officer/queue"><mat-icon>inbox</mat-icon>Incoming queue</a>
        </div>
      </div>

      @if (error()) {
        <div class="alert alert-danger"><mat-icon>error_outline</mat-icon><span>{{ error() }}</span></div>
      }

      <form [formGroup]="filterForm" (ngSubmit)="applyFilters()" class="filter-bar card">
        <mat-form-field appearance="outline" class="filter-field grow">
          <mat-label>Search</mat-label>
          <mat-icon matPrefix>search</mat-icon>
          <input matInput formControlName="search" placeholder="Claim, customer, policy…" />
        </mat-form-field>
        <mat-form-field appearance="outline" class="filter-field">
          <mat-label>Status</mat-label>
          <mat-select formControlName="status">
            <mat-option value="">All statuses</mat-option>
            @for (item of statuses; track item) {
              <mat-option [value]="item">{{ statusLabel(item) }}</mat-option>
            }
          </mat-select>
        </mat-form-field>
        <mat-form-field appearance="outline" class="filter-field">
          <mat-label>Claim type</mat-label>
          <mat-select formControlName="claimType">
            <mat-option value="">All types</mat-option>
            <mat-option value="MOTOR">Motor</mat-option>
            <mat-option value="PROPERTY">Property</mat-option>
          </mat-select>
        </mat-form-field>
        <mat-form-field appearance="outline" class="filter-field">
          <mat-label>Priority</mat-label>
          <mat-select formControlName="priority">
            <mat-option value="">All priorities</mat-option>
            @for (item of priorities; track item) {
              <mat-option [value]="item">{{ titleCase(item) }}</mat-option>
            }
          </mat-select>
        </mat-form-field>
        <mat-form-field appearance="outline" class="filter-field date-field">
          <mat-label>Submitted from</mat-label>
          <input matInput type="date" formControlName="dateFrom" />
        </mat-form-field>
        <mat-form-field appearance="outline" class="filter-field date-field">
          <mat-label>Submitted to</mat-label>
          <input matInput type="date" formControlName="dateTo" />
        </mat-form-field>
        <mat-form-field appearance="outline" class="filter-field">
          <mat-label>Overdue</mat-label>
          <mat-select formControlName="overdue">
            <mat-option value="">Any</mat-option>
            <mat-option value="true">Overdue only</mat-option>
          </mat-select>
        </mat-form-field>
        <div class="filter-actions">
          <button mat-flat-button color="primary" type="submit"><mat-icon>filter_alt</mat-icon>Apply</button>
          <button mat-stroked-button type="button" (click)="resetFilters()">Reset</button>
        </div>
      </form>

      <section class="card">
        <div class="card-header">
          <div><h2>Assigned to me</h2><p>{{ result()?.totalCount ?? 0 }} claim{{ (result()?.totalCount ?? 0) === 1 ? '' : 's' }} match this view</p></div>
        </div>
        @if (loading()) {
          <div class="loading-state"><div class="spinner"></div><span>Loading your assigned claims…</span></div>
        } @else if (!result() || result()!.items.length === 0) {
          <div class="empty-state">
            <div class="empty-icon"><mat-icon>assignment</mat-icon></div>
            <h3>No assigned claims match</h3>
            <p>Try clearing the filters, or pick up a new claim from the incoming queue.</p>
            <a mat-flat-button color="primary" routerLink="/officer/queue">Open incoming queue</a>
          </div>
        } @else {
          <div class="table-wrap">
            <table class="data-table">
              <thead>
                <tr>
                  <th>Claim</th>
                  <th>Customer</th>
                  <th>Type</th>
                  <th class="text-right">Claimed</th>
                  <th class="text-right">Reserve (this claim)</th>
                  <th>Priority</th>
                  <th>Status</th>
                  <th>Updated</th>
                  <th></th>
                </tr>
              </thead>
              <tbody>
                @for (claim of result()!.items; track claim.id) {
                  <tr>
                    <td>
                      <a class="table-link" [routerLink]="['/officer/claims', claim.id]">{{ claim.claimNumber }}</a>
                      <div class="cell-sub">{{ claim.market }} · {{ claim.policyNumber }}</div>
                    </td>
                    <td>{{ claim.customerName }}</td>
                    <td><span class="type-pill"><mat-icon>{{ claim.claimType === 'MOTOR' ? 'directions_car' : 'home_work' }}</mat-icon>{{ claimTypeLabel(claim.claimType) }}</span></td>
                    <td class="text-right"><strong>{{ money(claim.claimedAmount, claim.currency) }}</strong><div class="cell-sub">{{ myr(claim.claimedAmountMyr) }}</div></td>
                    <td class="text-right"><strong>{{ money(claim.estimatedReserve, claim.currency) }}</strong><div class="cell-sub">{{ myr(claim.estimatedReserveMyr) }}</div></td>
                    <td><span [class]="'chip chip-' + priorityTone(claim.priority)">{{ titleCase(claim.priority) }}</span></td>
                    <td>
                      <span [class]="'chip chip-' + statusTone(claim.status)">{{ statusLabel(claim.status) }}</span>
                      @if (claim.isOverdue) { <div class="cell-sub overdue-text"><mat-icon>schedule</mat-icon>Overdue · {{ claim.daysOpen }} days</div> }
                    </td>
                    <td>{{ timeAgo(claim.updatedAt) }}<div class="cell-sub">{{ formatDate(claim.updatedAt) }}</div></td>
                    <td class="text-right"><a mat-flat-button color="primary" [routerLink]="['/officer/claims', claim.id]">Open claim</a></td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
          <mat-paginator
            [length]="result()!.totalCount"
            [pageSize]="pageSize"
            [pageIndex]="page() - 1"
            [pageSizeOptions]="[5, 10, 20]"
            (page)="onPage($event)"
            showFirstLastButtons
          />
        }
      </section>
    </div>
  `,
})
export class OfficerAssignedComponent {
  private readonly api = inject(ApiService);
  private readonly fb = inject(FormBuilder);

  readonly loading = signal(true);
  readonly error = signal<string | null>(null);
  readonly page = signal(1);
  pageSize = 10;
  readonly result = signal<PagedResult<ClaimSummary> | null>(null);
  readonly statuses = CLAIM_STATUSES;
  readonly priorities = ['CRITICAL', 'HIGH', 'MEDIUM', 'LOW'];

  readonly filterForm = this.fb.nonNullable.group({
    search: [''],
    status: [''],
    claimType: [''],
    priority: [''],
    overdue: [''],
    dateFrom: [''],
    dateTo: [''],
  });

  readonly claimTypeLabel = claimTypeLabel;
  readonly formatDate = formatDate;
  readonly money = money;
  readonly myr = myr;
  readonly priorityTone = priorityTone;
  readonly statusLabel = statusLabel;
  readonly statusTone = statusTone;
  readonly timeAgo = timeAgo;
  readonly titleCase = titleCase;

  ngOnInit(): void {
    void this.load();
  }

  applyFilters(): void {
    this.page.set(1);
    void this.load();
  }

  resetFilters(): void {
    this.filterForm.reset({ search: '', status: '', claimType: '', priority: '', overdue: '', dateFrom: '', dateTo: '' });
    this.page.set(1);
    void this.load();
  }

  onPage(event: PageEvent): void {
    this.pageSize = event.pageSize;
    this.page.set(event.pageIndex + 1);
    void this.load();
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    this.error.set(null);
    try {
      const raw = this.filterForm.getRawValue();
      this.result.set(
        await firstValueFrom(
          this.api.getAssigned({
            search: raw.search,
            status: raw.status,
            claimType: raw.claimType,
            priority: raw.priority,
            overdue: raw.overdue === 'true' ? true : undefined,
            dateFrom: raw.dateFrom,
            dateTo: raw.dateTo,
            page: this.page(),
            pageSize: this.pageSize,
          })
        )
      );
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }
}
