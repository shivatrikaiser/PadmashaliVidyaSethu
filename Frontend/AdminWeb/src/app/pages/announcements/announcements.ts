import { DatePipe } from '@angular/common';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { map } from 'rxjs';

import { environment } from '../../../environments/environment';
import { ApiResponse, errorMessage } from '../../core/api';
import { todayInIndia } from '../events/events';

type Kind = 'announcement' | 'opportunity';

interface Announcement {
  id: number;
  kind: Kind;
  category: string | null;
  title: string;
  body: string;
  linkUrl: string | null;
  publishDate: string;
  expiryDate: string | null;
  isActive: boolean;
  lastChangedDate: string;
  lastChangedBy: string | null;
}

interface Form {
  kind: Kind;
  category: string;
  title: string;
  body: string;
  linkUrl: string;
  publishDate: string;
  expiryDate: string;
  isActive: boolean;
}

export const CATEGORIES: Record<string, string> = {
  scholarship: 'Scholarship',
  training: 'Training',
  job: 'Job',
  other: 'Other',
};

const MAX_TITLE = 150;
const MAX_BODY = 2000;

/**
 * Announcements (news from the Sangha) and opportunities (scholarships, training, jobs) on the app's home screen.
 * Members see an item from its publish date until its expiry date; hiding it removes it from the app at once.
 */
@Component({
  selector: 'app-announcements',
  imports: [FormsModule, DatePipe],
  templateUrl: './announcements.html',
  styleUrl: './announcements.scss',
})
export class Announcements {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiBaseUrl}/api/v1/admin/announcements`;

  protected readonly categories = CATEGORIES;
  protected readonly categoryKeys = Object.keys(CATEGORIES);
  protected readonly maxTitle = MAX_TITLE;
  protected readonly maxBody = MAX_BODY;

  protected readonly items = signal<Announcement[] | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly message = signal<string | null>(null);
  protected readonly fieldErrors = signal<Record<string, string>>({});
  protected readonly busy = signal(false);
  /** Id of the item in the form; null = new. */
  protected readonly editingId = signal<number | null>(null);
  protected readonly filter = signal<'all' | Kind>('all');

  protected form: Form = blankForm();

  constructor() {
    this.load();
  }

  protected shown(list: Announcement[]): Announcement[] {
    const f = this.filter();
    return f === 'all' ? list : list.filter((a) => a.kind === f);
  }

  protected status(a: Announcement): string {
    if (!a.isActive) return 'Hidden';
    const today = todayInIndia();
    if (a.publishDate > today) return 'Scheduled';
    if (a.expiryDate && a.expiryDate < today) return 'Expired';
    return 'Showing';
  }

  protected edit(a: Announcement): void {
    this.editingId.set(a.id);
    this.form = {
      kind: a.kind,
      category: a.category ?? '',
      title: a.title,
      body: a.body,
      linkUrl: a.linkUrl ?? '',
      publishDate: a.publishDate,
      expiryDate: a.expiryDate ?? '',
      isActive: a.isActive,
    };
    this.fieldErrors.set({});
    this.message.set(null);
    window.scrollTo({ top: 0, behavior: 'smooth' });
  }

  protected newItem(kind: Kind = 'announcement'): void {
    this.editingId.set(null);
    this.form = blankForm(kind);
    this.fieldErrors.set({});
  }

  /** Show / hide straight from the list. */
  protected toggle(a: Announcement): void {
    if (a.isActive && !confirm(`Hide "${a.title}" from the app?`)) return;
    this.save(a.id, { ...toRequest(a), isActive: !a.isActive });
  }

  protected submit(): void {
    const f = this.form;
    this.save(this.editingId(), {
      kind: f.kind,
      category: f.kind === 'opportunity' ? f.category || null : null,
      title: f.title.trim(),
      body: f.body.trim(),
      linkUrl: f.linkUrl.trim() || null,
      publishDate: f.publishDate || null,
      expiryDate: f.expiryDate || null,
      isActive: f.isActive,
    });
  }

  protected err(field: string): string | undefined {
    return this.fieldErrors()[field];
  }

  private save(id: number | null, request: object): void {
    this.busy.set(true);
    this.error.set(null);
    this.message.set(null);
    this.fieldErrors.set({});
    const call = id === null
      ? this.http.post<ApiResponse<Announcement>>(this.url, request)
      : this.http.put<ApiResponse<Announcement>>(`${this.url}/${id}`, request);
    call.subscribe({
      next: (r) => {
        this.busy.set(false);
        const saved = r.data!;
        this.message.set(`Saved "${saved.title}" - ${this.status(saved).toLowerCase()} in the app.`);
        if (this.editingId() === id) this.newItem(saved.kind);
        this.load();
      },
      error: (e: unknown) => {
        this.busy.set(false);
        this.fieldErrors.set(fieldErrors(e));
        this.error.set(errorMessage(e));
      },
    });
  }

  private load(): void {
    this.http
      .get<ApiResponse<Announcement[]>>(this.url)
      .pipe(map((r) => r.data!))
      .subscribe({
        next: (list) => this.items.set(list),
        error: (e: unknown) => this.error.set(errorMessage(e)),
      });
  }
}

function blankForm(kind: Kind = 'announcement'): Form {
  return { kind, category: '', title: '', body: '', linkUrl: '', publishDate: todayInIndia(), expiryDate: '', isActive: true };
}

function toRequest(a: Announcement): object {
  return {
    kind: a.kind, category: a.category, title: a.title, body: a.body, linkUrl: a.linkUrl,
    publishDate: a.publishDate, expiryDate: a.expiryDate, isActive: a.isActive,
  };
}

/** Field → message from a validation response. */
function fieldErrors(error: unknown): Record<string, string> {
  if (!(error instanceof HttpErrorResponse)) return {};
  const body = error.error as Partial<ApiResponse<unknown>> | null;
  const result: Record<string, string> = {};
  for (const e of body?.errors ?? []) if (e.field) result[e.field] ??= e.message;
  return result;
}
