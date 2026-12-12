import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatProgressBar } from '@angular/material/progress-bar';
import Papa from 'papaparse';
import { firstValueFrom, timer } from 'rxjs';
import { API, Attempt, diagnostic, periods } from './api';
import { Icon } from './icon';

@Component({
  selector: 'wb-import-dialog',
  imports: [FormsModule, MatButtonModule, MatDialogModule, MatProgressBar, Icon],
  templateUrl: './import-dialog.html'
})
export class ImportDialog {
  private readonly http = inject(HttpClient);
  private readonly dialog = inject(MatDialogRef<ImportDialog>);
  private key = crypto.randomUUID();
  private monitor?: string;

  readonly periods = periods;
  readonly error = signal('');
  readonly status = signal('');
  readonly file = signal<File | null>(null);
  readonly headers = signal<string[]>([]);
  retry = false;
  displayName = '';
  unit = '';
  period = 'NonStandard';
  timestampColumn = '';
  valueColumn = '';

  alignment = 'Unrestricted';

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

  async publish() {
    const file = this.file();
    if (!file || this.status() || this.alignment !== this.requiredAlignment) return;
    this.dialog.disableClose = true;
    this.status.set('Uploading and validating…');
    this.error.set('');
    try {
      if (!this.monitor) {
        const data = new FormData();
        data.append('displayName', this.displayName.trim());
        data.append('unit', this.unit.trim());
        data.append('period', this.period);
        data.append('alignment', this.alignment);
        data.append('timestampColumn', this.timestampColumn);
        data.append('valueColumn', this.valueColumn);
        data.append('file', file);
        const accepted = await firstValueFrom(this.http.post<{ attemptId: string }>(
          API + '/series/imports', data, { headers: { 'Idempotency-Key': this.key } }
        ));
        this.monitor = API + '/attempts/' + accepted.attemptId;
      }

      this.status.set('Publishing the series…');
      while (true) {
        const attempt = await firstValueFrom(this.http.get<Attempt>(this.monitor));
        if (attempt.status === 'Succeeded') {
          this.dialog.close(this.displayName.trim());
          return;
        }
        if (attempt.status === 'Failed') {
          this.failed(attempt.detail ?? 'Publication failed. Check the CSV and try again.');
          return;
        }
        await firstValueFrom(timer(750));
      }
    } catch (error) {
      // If the request might have committed, retry the same key or resume the known attempt.
      if (!this.monitor && error instanceof HttpErrorResponse && error.status >= 400 && error.status < 500) {
        this.failed(diagnostic(error));
      } else {
        this.retry = true;
        this.error.set(diagnostic(error));
      }
    } finally {
      this.status.set('');
      this.dialog.disableClose = false;
    }
  }

  private failed(message: string) {
    this.monitor = undefined;
    this.key = crypto.randomUUID();
    this.retry = false;
    this.error.set(message);
  }
}
