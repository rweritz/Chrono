import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatProgressBar } from '@angular/material/progress-bar';
import Papa from 'papaparse';
import { firstValueFrom, timer } from 'rxjs';
import { API, Attempt, Series, Version, diagnostic, periods } from './api';
import { Icon } from './icon';
import { VersionList } from './version-list';

export interface ImportResult {
  displayName: string;
  noChange: boolean;
}

@Component({
  selector: 'wb-import-dialog',
  imports: [FormsModule, MatButtonModule, MatDialogModule, MatProgressBar, Icon, VersionList],
  templateUrl: './import-dialog.html'
})
export class ImportDialog {
  private readonly http = inject(HttpClient);
  private readonly dialog = inject(MatDialogRef<ImportDialog, ImportResult>);
  private key = crypto.randomUUID();
  private monitor?: string;

  readonly periods = periods;
  private readonly data = inject<{ seriesId?: string; manual: boolean }>(MAT_DIALOG_DATA);
  readonly seriesId = this.data.seriesId;
  manual = this.data.manual;
  points: { at: string; value: number | null }[] = [{ at: '', value: null }];

  addPoint() {
    const previous = this.points.at(-1)?.at;
    const period = this.base()?.period ?? this.period;
    const minutes = new Map([
      ['FiveMinutes', 5], ['QuaterHour', 15], ['HalfHour', 30], ['Hour', 60],
      ['HalfDay', 720], ['Day', 1440], ['Week', 10080]
    ]);
    const months = new Map([['Month', 1], ['QuaterYear', 3], ['HalfYear', 6], ['Year', 12]]);
    let at = '';
    if (previous && period !== 'NonStandard') {
      const next = new Date(previous + 'Z');
      if (months.has(period)) next.setUTCMonth(next.getUTCMonth() + months.get(period)!);
      else next.setUTCMinutes(next.getUTCMinutes() + minutes.get(period)!);
      if (Number.isFinite(next.getTime())) at = next.toISOString().slice(0, 19);
    }
    this.points.push({ at, value: null });
  }

  get duplicateTime() {
    const times = this.points.filter(p => p.at).map(p => Date.parse(p.at + 'Z'));
    return new Set(times).size !== times.length;
  }
  readonly base = signal<Series | null>(null);
  operation = 'Append';
  restore?: Version;
  stale = false;
  readonly error = signal('');
  readonly status = signal('');
  readonly file = signal<File | null>(null);
  readonly headers = signal<string[]>([]);
  retry = false;
  displayName = '';
  period = 'NonStandard';
  timestampColumn = '';
  valueColumn = '';

  alignment = 'Unrestricted';

  constructor() {
    if (this.seriesId) this.loadBase();
  }

  // Bind once, even if polling or another tab advances current during the edit.
  async loadBase() {
    this.error.set('');
    this.status.set('Loading current source…');
    try {
      const base = await firstValueFrom(this.http.get<Series>(API + '/series/' + this.seriesId));
      this.base.set(base);
      this.stale = false;
    } catch (error) {
      this.error.set(diagnostic(error));
    } finally {
      this.status.set('');
    }
  }

  get canPublish() {
    if (this.status() || this.stale) return false;
    if (this.seriesId) {
      if (!this.base()?.currentVersionId) return false;
      if (this.operation === 'Restore') return !!this.restore;
    } else if (this.alignment !== this.requiredAlignment || !this.displayName.trim()) {
      return false;
    }
    if (this.manual) {
      return !this.duplicateTime && this.points.every(p => p.at &&
        (Number.isFinite(p.value) || (this.operation === 'Correction' && p.value === null)));
    }
    return this.headers().length > 0 && this.timestampColumn !== this.valueColumn;
  }

  selectPeriod(period: string) {
    this.period = period;
    this.alignment = this.requiredAlignment;
  }

  get requiredAlignment() {
    return this.period === 'NonStandard' ? 'Unrestricted' : 'UTC';
  }

  choose(file?: File) {
    if (!file || this.retry) return;
    this.file.set(file);
    this.headers.set([]);
    this.error.set('');
    this.status.set('Reading column names…');
    // Read just the header so the browser never needs a second copy of the upload.
    Papa.parse<string[]>(file, {
      delimiter: ',',
      preview: 1,
      chunkSize: 64 * 1024,
      chunk: (result, parser) => {
        parser.abort();
        if (file !== this.file()) return;
        const header = result.data[0] ?? [];
        if (result.errors.length || header.length < 2 || new Set(header).size !== header.length ||
            header.some(column => !column.trim())) {
          this.error.set('Use a comma-separated header under 64 KiB with at least two unique, nonempty column names.');
          return;
        }
        this.headers.set(header);
        this.timestampColumn = header.find(column => /^(timestamp|time|date|at)$/i.test(column)) ?? header[0];
        const candidates = header.filter(column => column !== this.timestampColumn);
        this.valueColumn = candidates.find(column => /^value$/i.test(column)) ?? candidates[0];
      },
      complete: () => {
        if (file === this.file()) this.status.set('');
      },
      error: () => {
        if (file !== this.file()) return;
        this.status.set('');
        this.error.set('Could not read the file. Select a readable UTF-8 CSV.');
      }
    });
  }

  private payload() {
    const data = new FormData();
    if (this.seriesId) {
      data.append('operation', this.operation);
      data.append('baseVersionId', this.base()!.currentVersionId!);
      if (this.operation === 'Restore') {
        data.append('restoredFromVersionId', this.restore!.versionId);
        return data;
      }
    } else {
      data.append('displayName', this.displayName.trim());
      data.append('period', this.period);
      data.append('alignment', this.alignment);
    }
    if (this.manual) {
      // Share the streaming validator, publication history and retry semantics with file uploads.
      const rows = this.points.map(p => [new Date(p.at + 'Z').toISOString(), p.value]);
      const csv = Papa.unparse([['timestamp', 'value'], ...rows]);
      data.append('timestampColumn', 'timestamp');
      data.append('valueColumn', 'value');
      data.append('file', new Blob([csv], { type: 'text/csv' }), 'points.csv');
      return data;
    }
    data.append('timestampColumn', this.timestampColumn);
    data.append('valueColumn', this.valueColumn);
    data.append('file', this.file()!);
    return data;
  }

  async publish() {
    if (!this.canPublish) return;
    this.dialog.disableClose = true;
    this.status.set(this.operation !== 'Restore' && this.manual ? 'Validating points…' : this.operation === 'Restore' ? 'Preparing restoration…' : 'Uploading and validating…');
    this.error.set('');
    try {
      if (!this.monitor) {
        const path = this.seriesId ? this.seriesId + '/source-versions' : 'imports';
        const accepted = await firstValueFrom(this.http.post<{ attemptId: string }>(
          API + '/series/' + path, this.payload(), { headers: { 'Idempotency-Key': this.key } }
        ));
        this.monitor = API + '/attempts/' + accepted.attemptId;
      }

      this.status.set('Publishing the series…');
      while (true) {
        const attempt = await firstValueFrom(this.http.get<Attempt>(this.monitor));
        if (attempt.status === 'Succeeded' || attempt.status === 'NoChange') {
          this.dialog.close({
            displayName: this.base()?.displayName ?? this.displayName.trim(),
            noChange: attempt.status === 'NoChange'
          });
          return;
        }
        if (attempt.status === 'Superseded') {
          this.failed(attempt.detail ?? 'This edit was superseded.', true);
          return;
        }
        if (attempt.status === 'Failed') {
          this.failed(attempt.detail ?? 'Publication failed. Check the points and try again.');
          return;
        }
        await firstValueFrom(timer(750));
      }
    } catch (error) {
      // If the request might have committed, retry the same key or resume the known attempt.
      if (!this.monitor && error instanceof HttpErrorResponse && error.status >= 400 && error.status < 500) {
        this.failed(diagnostic(error), !!this.seriesId && error.status === 409);
      } else {
        this.retry = true;
        this.error.set(diagnostic(error));
      }
    } finally {
      this.status.set('');
      this.dialog.disableClose = false;
    }
  }

  private failed(message: string, stale = false) {
    this.monitor = undefined;
    this.key = crypto.randomUUID();
    this.retry = false;
    this.stale = stale;
    this.error.set(stale ? 'The source changed elsewhere. ' + message : message);
  }
}
