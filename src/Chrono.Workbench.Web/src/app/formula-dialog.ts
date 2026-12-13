import { HttpClient, HttpErrorResponse, HttpResponse } from '@angular/common/http';
import { Component, DestroyRef, ElementRef, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { Subscription, firstValueFrom } from 'rxjs';
import { API, Definition, FormulaDiagnostic, FormulaPreview, FormulaSave, MissingValuePolicy, diagnostic, periods } from './api';
import { Library } from './library';
import { SheetStore } from './sheet-store';

export interface FormulaResult {
  saved: FormulaSave;
  newName?: string;
}

@Component({
  selector: 'wb-formula-dialog',
  imports: [FormsModule, Library, MatButtonModule, MatDialogModule],
  templateUrl: './formula-dialog.html'
})
export class FormulaDialog {
  private readonly http = inject(HttpClient);
  private readonly dialog = inject(MatDialogRef<FormulaDialog, FormulaResult>);
  private readonly sheet = inject(SheetStore);
  private readonly editor = viewChild.required<ElementRef<HTMLTextAreaElement>>('editor');
  readonly data = inject<{ seriesId: string; displayName: string } | null>(MAT_DIALOG_DATA);
  private readonly definitionUrl = API + '/series/' + this.data?.seriesId + '/definition';
  private readonly key = crypto.randomUUID();
  private previewRequest?: Subscription;
  private etag?: string;

  readonly periods = periods;
  readonly error = signal('');
  readonly busy = signal(false);
  readonly previewing = signal(false);
  readonly preview = signal<FormulaPreview | null>(null);
  readonly diagnostics = signal<FormulaDiagnostic[]>([]);
  readonly conflict = signal<HttpResponse<Definition> | null>(null);
  readonly reloadRequired = signal(false);
  readonly retry = signal(false);
  readonly revision = signal('');
  displayName = this.data?.displayName ?? '';
  formulaName = '';
  expression = '';
  policy: MissingValuePolicy = 'Intersection';
  unit = '';
  from: string;
  to: string;

  constructor() {
    inject(DestroyRef).onDestroy(() => this.previewRequest?.unsubscribe());
    const range = this.sheet.range();
    const start = range.from ?? this.sheet.page()?.rows[0]?.at ?? new Date().toISOString();
    this.from = start.slice(0, 10);
    this.to = range.to?.slice(0, 10) ?? new Date(Date.parse(this.from) + 7 * 86400000).toISOString().slice(0, 10);
    if (this.data) this.loadDefinition();
  }

  async loadDefinition() {
    this.busy.set(true);
    this.error.set('');
    try {
      const current = await firstValueFrom(this.http.get<Definition>(this.definitionUrl, { observe: 'response' }));
      this.reloadRequired.set(false);
      if (this.etag) this.conflict.set(current);
      else this.useDefinition(current, false);
    } catch (error) {
      // The write failed its precondition. Do not retry with the old ETag if comparison also fails.
      this.reloadRequired.set(!!this.etag);
      this.error.set(diagnostic(error));
    } finally {
      this.busy.set(false);
    }
  }

  useDefinition(response: HttpResponse<Definition>, keepDraft: boolean) {
    this.changed();
    this.conflict.set(null);
    this.etag = response.headers.get('ETag')!;
    this.revision.set(response.body!.desiredFormulaRevisionId);
    this.unit = response.body!.unit;
    if (!keepDraft) {
      this.expression = response.body!.expression;
      this.policy = response.body!.missingValuePolicy;
    }
  }

  insert(name: string) {
    const field = this.editor().nativeElement;
    field.setRangeText(name, field.selectionStart, field.selectionEnd, 'end');
    this.expression = field.value;
    field.focus();
    this.changed();
  }

  locate(diagnostic: FormulaDiagnostic) {
    const field = this.editor().nativeElement;
    field.focus();
    field.setSelectionRange(diagnostic.start, diagnostic.start + diagnostic.length);
  }

  changed() {
    // Cancel even when a change is followed by no further preview.
    this.previewRequest?.unsubscribe();
    this.previewing.set(false);
    this.preview.set(null);
    this.error.set('');
    this.diagnostics.set([]);
  }

  private draft() {
    return { expression: this.expression, unit: this.unit.trim() || undefined, missingValuePolicy: this.policy };
  }

  check() {
    this.changed();
    this.previewing.set(true);
    this.previewRequest = this.http.post<FormulaPreview>(API + '/formula-previews', {
      ...this.draft(), seriesId: this.data?.seriesId,
      from: this.from + 'T00:00:00Z', to: this.to + 'T00:00:00Z'
    }).subscribe({
      next: result => {
        this.preview.set(result);
        this.diagnostics.set(result.diagnostics);
        this.previewing.set(false);
      },
      error: error => {
        this.error.set(diagnostic(error));
        this.previewing.set(false);
      }
    });
  }

  async save() {
    if (this.busy() || this.reloadRequired() || this.conflict()) return;
    this.changed();
    this.busy.set(true);
    this.dialog.disableClose = true;
    try {
      const request = this.data
        ? this.http.put<FormulaSave>(this.definitionUrl, this.draft(), { headers: { 'If-Match': this.etag! } })
        : this.http.post<FormulaSave>(API + '/series/derived', {
            ...this.draft(), displayName: this.displayName.trim(), formulaName: this.formulaName
          }, { headers: { 'Idempotency-Key': this.key } });
      const saved = await firstValueFrom(request);
      this.dialog.close({ saved, newName: this.data ? undefined : this.displayName.trim() });
    } catch (error) {
      if (error instanceof HttpErrorResponse && error.status === 412 && this.data) {
        await this.loadDefinition();
      } else {
        // Keep the exact create payload and key if the commit outcome is unknown.
        this.retry.set(!this.data && (!(error instanceof HttpErrorResponse) || !error.status || error.status >= 500));
        if (error instanceof HttpErrorResponse && error.error?.diagnostics?.length) {
          this.diagnostics.set(error.error.diagnostics);
        } else {
          this.error.set(diagnostic(error));
        }
      }
    } finally {
      this.busy.set(false);
      this.dialog.disableClose = false;
    }
  }
}
