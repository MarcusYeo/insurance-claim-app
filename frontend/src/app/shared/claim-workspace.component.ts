import { Component, computed, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatTabsModule } from '@angular/material/tabs';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { Observable, firstValueFrom } from 'rxjs';
import { ApiService } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import {
  apiErrorMessage,
  claimTypeLabel,
  decisionLabel,
  fileSize,
  formatDate,
  formatDateTime,
  initials,
  marketName,
  money,
  myr,
  priorityTone,
  statusLabel,
  statusTone,
  timeAgo,
  titleCase,
} from '../core/format';
import { ClaimDetail, DocumentInfo, Officer } from '../core/models';

@Component({
  selector: 'app-claim-workspace',
  imports: [
    RouterLink,
    ReactiveFormsModule,
    MatTabsModule,
    MatButtonModule,
    MatIconModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatProgressSpinnerModule,
  ],
  templateUrl: './claim-workspace.component.html',
})
export class ClaimWorkspaceComponent {
  private readonly api = inject(ApiService);
  private readonly auth = inject(AuthService);
  private readonly route = inject(ActivatedRoute);
  private readonly fb = inject(FormBuilder);

  readonly loading = signal(true);
  readonly error = signal<string | null>(null);
  readonly actionError = signal<string | null>(null);
  readonly actionSuccess = signal<string | null>(null);
  readonly busy = signal<string | null>(null);
  readonly uploading = signal(false);
  readonly claim = signal<ClaimDetail | null>(null);
  readonly officers = signal<Officer[]>([]);
  readonly tabIndex = signal(0);
  readonly selectedFile = signal<File | null>(null);
  readonly docType = signal('Assessment report');

  readonly isManager = computed(() => this.auth.user()?.role === 'CLAIMS_MANAGER');
  readonly currentOfficerId = computed(() => this.auth.user()?.officerId ?? null);
  readonly modeLabel = computed(() => (this.isManager() ? 'Claims Manager' : 'Claims Officer'));
  readonly backLink = computed(() => (this.isManager() ? '/manager/claims' : '/officer/assigned'));
  readonly isAssignedToMe = computed(() => {
    const claim = this.claim();
    return !!claim && !!this.currentOfficerId() && claim.assignedOfficerId === this.currentOfficerId();
  });
  readonly canAct = computed(() => this.isManager() || this.isAssignedToMe());
  readonly status = computed(() => this.claim()?.status ?? '');
  readonly remainingBalance = computed(() => {
    const claim = this.claim();
    return claim ? Math.max(0, claim.estimatedReserve - claim.totalPaid) : 0;
  });

  readonly canPickup = computed(() => !this.isManager() && this.status() === 'NEW' && !this.claim()?.assignedOfficerId);
  readonly canAssess = computed(
    () => this.canAct() && ['ASSIGNED', 'UNDER_ASSESSMENT', 'CUSTOMER_RESPONDS', 'ASSESSED', 'PENDING_APPROVAL'].includes(this.status()) && !!this.claim()?.assignedOfficerId
  );
  readonly canRequestInfo = computed(
    () => !this.isManager() && this.isAssignedToMe() && ['ASSIGNED', 'UNDER_ASSESSMENT', 'CUSTOMER_RESPONDS', 'ASSESSED', 'PENDING_APPROVAL'].includes(this.status())
  );
  readonly canReserve = computed(
    () => this.canAct() && ['ASSIGNED', 'UNDER_ASSESSMENT', 'PENDING_INFORMATION', 'CUSTOMER_RESPONDS', 'ASSESSED', 'PENDING_APPROVAL'].includes(this.status()) && (this.claim()?.totalPaid ?? 0) === 0
  );
  readonly canApprove = computed(() => this.canAct() && ['UNDER_ASSESSMENT', 'ASSESSED', 'PENDING_APPROVAL'].includes(this.status()));
  readonly canReject = computed(
    () => this.canAct() && ['ASSIGNED', 'UNDER_ASSESSMENT', 'PENDING_INFORMATION', 'CUSTOMER_RESPONDS', 'ASSESSED', 'PENDING_APPROVAL'].includes(this.status())
  );
  readonly canSettle = computed(() => this.canAct() && this.status() === 'APPROVED');
  readonly canPay = computed(
    () => !this.isManager() && this.isAssignedToMe() && ['APPROVED', 'SETTLEMENT', 'PAID'].includes(this.status()) && this.remainingBalance() > 0
  );
  readonly canAssign = computed(() => this.isManager() && !['REJECTED', 'SETTLED'].includes(this.status()));

  readonly documentTypes = ['Assessment report', 'Photographs', 'Repair estimate', 'Invoice / receipt', 'Police report', 'Loss adjuster report', 'Settlement document', 'Supporting document'];
  readonly paymentMethods = ['Bank transfer', 'Cheque', 'GIRO', 'InstaPay', 'PromptPay', 'FPX'];

  readonly assessForm = this.fb.nonNullable.group({
    assessmentNotes: ['', [Validators.required, Validators.minLength(5), Validators.maxLength(4000)]],
    recommendedAmount: [0, [Validators.required, Validators.min(0)]],
  });
  readonly infoForm = this.fb.nonNullable.group({
    message: ['', [Validators.required, Validators.minLength(5), Validators.maxLength(2000)]],
  });
  readonly reserveForm = this.fb.nonNullable.group({
    estimatedReserve: [0, [Validators.required, Validators.min(0)]],
    reason: ['', [Validators.required, Validators.minLength(3), Validators.maxLength(1000)]],
  });
  readonly approveForm = this.fb.nonNullable.group({
    approvedAmount: [0, [Validators.required, Validators.min(0.01)]],
    notes: [''],
  });
  readonly rejectForm = this.fb.nonNullable.group({
    reason: ['', [Validators.required, Validators.minLength(5), Validators.maxLength(2000)]],
  });
  readonly paymentForm = this.fb.nonNullable.group({
    amount: [0, [Validators.required, Validators.min(0.01)]],
    paymentReference: ['', [Validators.required, Validators.minLength(2), Validators.maxLength(80)]],
    paymentMethod: ['Bank transfer', [Validators.required]],
    notes: [''],
  });
  readonly assignForm = this.fb.nonNullable.group({
    officerId: ['', [Validators.required]],
    notes: [''],
  });

  readonly claimTypeLabel = claimTypeLabel;
  readonly decisionLabel = decisionLabel;
  readonly fileSize = fileSize;
  readonly formatDate = formatDate;
  readonly formatDateTime = formatDateTime;
  readonly initials = initials;
  readonly marketName = marketName;
  readonly money = money;
  readonly myr = myr;
  readonly priorityTone = priorityTone;
  readonly statusLabel = statusLabel;
  readonly statusTone = statusTone;
  readonly timeAgo = timeAgo;
  readonly titleCase = titleCase;

  assessmentUnavailableMessage(claim: ClaimDetail): string {
    if (claim.status === 'PENDING_INFORMATION') {
      return 'This claim is awaiting a customer response. Assessment resumes once the customer responds.';
    }
    if (!this.isManager() && !this.isAssignedToMe()) {
      return 'Only the assigned Claims Officer or a Claims Manager can assess this claim.';
    }
    if (['NEW', 'SUBMITTED'].includes(claim.status)) {
      return 'Pick up the claim from the incoming queue before assessing it.';
    }
    return `Assessment is not available while the claim is ${statusLabel(claim.status)}.`;
  }

  reserveUnavailableMessage(claim: ClaimDetail): string {
    if (!this.isManager() && !this.isAssignedToMe()) {
      return 'Only the assigned Claims Officer or a Claims Manager can update the reserve.';
    }
    if (claim.totalPaid > 0) {
      return 'The reserve is locked once settlement payments have started.';
    }
    if (['APPROVED', 'SETTLEMENT', 'PAID', 'REJECTED', 'SETTLED'].includes(claim.status)) {
      return `The reserve is locked while the claim is ${statusLabel(claim.status)}.`;
    }
    return 'The reserve cannot be edited at this stage.';
  }

  async ngOnInit(): Promise<void> {
    await this.load(true);
  }

  onFileSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    this.selectedFile.set(input.files?.[0] ?? null);
    this.actionError.set(null);
  }

  async pickup(): Promise<void> {
    const claim = this.claim();
    if (!claim) return;
    await this.run('pickup', () => this.api.pickupClaim(claim.id), 'Claim picked up and assigned to you.');
  }

  async assign(): Promise<void> {
    const claim = this.claim();
    if (!claim) return;
    this.assignForm.markAllAsTouched();
    if (this.assignForm.invalid) {
      this.actionError.set('Select a Claims Officer to assign this claim.');
      return;
    }
    const value = this.assignForm.getRawValue();
    await this.run(
      'assign',
      () => this.api.assignClaim(claim.id, value.officerId, value.notes.trim() || undefined),
      'Claim assignment updated.'
    );
  }

  async assess(submitForApproval: boolean): Promise<void> {
    const claim = this.claim();
    if (!claim) return;
    this.assessForm.markAllAsTouched();
    if (this.assessForm.invalid) {
      this.actionError.set('Enter assessment notes and a valid recommended amount.');
      return;
    }
    const value = this.assessForm.getRawValue();
    const recommended = Number(value.recommendedAmount);
    if (submitForApproval && recommended <= 0) {
      this.actionError.set('A recommended settlement amount greater than zero is required before submitting for approval.');
      return;
    }
    if (recommended > claim.claimedAmount) {
      this.actionError.set('Recommended amount cannot exceed the claimed amount.');
      return;
    }
    await this.run(
      'assess',
      () =>
        this.api.assessClaim(claim.id, {
          assessmentNotes: value.assessmentNotes.trim(),
          recommendedAmount: recommended > 0 ? recommended : null,
          submitForApproval,
        }),
      submitForApproval ? 'Assessment submitted for approval.' : 'Assessment saved.'
    );
  }

  async requestInformation(): Promise<void> {
    const claim = this.claim();
    if (!claim) return;
    this.infoForm.markAllAsTouched();
    if (this.infoForm.invalid) {
      this.actionError.set('Enter a message of at least 5 characters for the customer.');
      return;
    }
    await this.run(
      'info',
      () => this.api.requestInformation(claim.id, this.infoForm.controls.message.value.trim()),
      'Additional information requested from the customer.'
    );
  }

  async updateReserve(): Promise<void> {
    const claim = this.claim();
    if (!claim) return;
    this.reserveForm.markAllAsTouched();
    if (this.reserveForm.invalid) {
      this.actionError.set('Enter a valid reserve amount and reason.');
      return;
    }
    const value = this.reserveForm.getRawValue();
    const reserve = Number(value.estimatedReserve);
    if (reserve > claim.claimedAmount) {
      this.actionError.set('Estimated reserve cannot exceed the claimed amount.');
      return;
    }
    await this.run(
      'reserve',
      () => this.api.updateReserve(claim.id, { estimatedReserve: reserve, reason: value.reason.trim() }),
      'Estimated reserve updated. The exposure update has been queued for asynchronous projection.'
    );
  }

  async approve(): Promise<void> {
    const claim = this.claim();
    if (!claim) return;
    this.approveForm.markAllAsTouched();
    if (this.approveForm.invalid) {
      this.actionError.set('Enter a valid approved amount.');
      return;
    }
    const value = this.approveForm.getRawValue();
    const amount = Number(value.approvedAmount);
    if (amount > claim.claimedAmount) {
      this.actionError.set('Approved amount cannot exceed the claimed amount.');
      return;
    }
    await this.run(
      'approve',
      () => this.api.approveClaim(claim.id, { approvedAmount: amount, notes: value.notes.trim() || undefined }),
      'Claim approved. The exposure update has been queued for asynchronous projection.'
    );
  }

  async reject(): Promise<void> {
    const claim = this.claim();
    if (!claim) return;
    this.rejectForm.markAllAsTouched();
    if (this.rejectForm.invalid) {
      this.actionError.set('Enter a rejection reason of at least 5 characters.');
      return;
    }
    await this.run('reject', () => this.api.rejectClaim(claim.id, this.rejectForm.controls.reason.value.trim()), 'Claim rejected. The exposure update has been queued for asynchronous projection.');
  }

  async beginSettlement(): Promise<void> {
    const claim = this.claim();
    if (!claim) return;
    await this.run('settlement', () => this.api.beginSettlement(claim.id), 'Settlement initiated. You can now record payments.');
  }

  async recordPayment(): Promise<void> {
    const claim = this.claim();
    if (!claim) return;
    this.paymentForm.markAllAsTouched();
    if (this.paymentForm.invalid) {
      this.actionError.set('Enter a valid payment amount and reference.');
      return;
    }
    const value = this.paymentForm.getRawValue();
    const amount = Number(value.amount);
    if (amount > this.remainingBalance()) {
      this.actionError.set(`Payment cannot exceed the remaining approved balance of ${money(this.remainingBalance(), claim.currency)}.`);
      return;
    }
    await this.run(
      'pay',
      () =>
        this.api.recordPayment(claim.id, {
          amount,
          paymentReference: value.paymentReference.trim(),
          paymentMethod: value.paymentMethod,
          notes: value.notes.trim() || undefined,
        }),
      'Payment recorded. The exposure update has been queued for asynchronous projection.'
    );
  }

  async upload(fileInput: HTMLInputElement): Promise<void> {
    const claim = this.claim();
    const file = this.selectedFile();
    if (!claim || !file || this.uploading()) return;
    this.uploading.set(true);
    this.actionError.set(null);
    this.actionSuccess.set(null);
    try {
      await firstValueFrom(this.api.uploadDocument(claim.id, file, this.docType()));
      await this.load(false, false);
      this.selectedFile.set(null);
      fileInput.value = '';
      this.actionSuccess.set(`${file.name} uploaded to the claim file.`);
    } catch (err) {
      this.actionError.set(apiErrorMessage(err));
    } finally {
      this.uploading.set(false);
    }
  }

  async download(doc: DocumentInfo): Promise<void> {
    const claim = this.claim();
    if (!claim) return;
    this.actionError.set(null);
    try {
      const response = await firstValueFrom(this.api.downloadDocument(claim.id, doc.id));
      const blob = response.body;
      if (!blob) throw new Error('Empty file');
      const url = URL.createObjectURL(blob);
      const anchor = document.createElement('a');
      anchor.href = url;
      anchor.download = doc.fileName;
      anchor.click();
      URL.revokeObjectURL(url);
    } catch (err) {
      this.actionError.set(apiErrorMessage(err));
    }
  }

  private async run(key: string, action: () => Observable<ClaimDetail>, successMessage: string): Promise<void> {
    if (this.busy()) return;
    this.busy.set(key);
    this.actionError.set(null);
    this.actionSuccess.set(null);
    try {
      const updated = await firstValueFrom(action());
      this.claim.set(updated);
      this.populateForms(updated);
      this.actionSuccess.set(successMessage);
    } catch (err) {
      this.actionError.set(apiErrorMessage(err));
    } finally {
      this.busy.set(null);
    }
  }

  private populateForms(claim: ClaimDetail): void {
    const latestRecommendation = claim.assessments.find((item) => item.recommendedAmount != null)?.recommendedAmount;
    const suggested = claim.approvedAmount > 0
      ? claim.approvedAmount
      : latestRecommendation ?? (claim.estimatedReserve > 0 ? claim.estimatedReserve : claim.claimedAmount);

    this.assessForm.reset({ assessmentNotes: '', recommendedAmount: suggested });
    this.infoForm.reset({ message: '' });
    this.reserveForm.reset({ estimatedReserve: claim.estimatedReserve > 0 ? claim.estimatedReserve : suggested, reason: '' });
    this.approveForm.reset({ approvedAmount: suggested, notes: '' });
    this.rejectForm.reset({ reason: '' });
    const remaining = Math.max(0, claim.estimatedReserve - claim.totalPaid);
    this.paymentForm.reset({ amount: remaining, paymentReference: '', paymentMethod: 'Bank transfer', notes: '' });
    this.assignForm.reset({ officerId: claim.assignedOfficerId ?? '', notes: '' });
  }

  private async load(showSpinner = true, setInitialTab = true): Promise<void> {
    const id = this.route.snapshot.paramMap.get('id');
    if (!id) {
      this.error.set('Claim reference is missing.');
      this.loading.set(false);
      return;
    }
    if (showSpinner) this.loading.set(true);
    this.error.set(null);
    try {
      const tasks: Promise<unknown>[] = [firstValueFrom(this.api.getClaim(id))];
      if (this.isManager() && this.officers().length === 0) {
        tasks.push(firstValueFrom(this.api.getManagerOfficers()));
      }
      const results = await Promise.all(tasks);
      const claim = results[0] as ClaimDetail;
      if (results[1]) {
        this.officers.set(results[1] as Officer[]);
      }
      this.claim.set(claim);
      if (setInitialTab) {
        this.tabIndex.set(this.initialTabFor(claim.status));
      }
      this.populateForms(claim);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }

  private initialTabFor(status: string): number {
    switch (status) {
      case 'UNDER_ASSESSMENT':
      case 'PENDING_INFORMATION':
      case 'CUSTOMER_RESPONDS':
      case 'ASSESSED':
      case 'PENDING_APPROVAL':
      case 'REJECTED':
        return 1;
      case 'APPROVED':
      case 'SETTLEMENT':
      case 'PAID':
      case 'SETTLED':
        return 2;
      default:
        return 0;
    }
  }
}
