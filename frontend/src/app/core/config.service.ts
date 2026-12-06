import { Injectable } from '@angular/core';
import { environment } from '../../environments/environment';

@Injectable({ providedIn: 'root' })
export class ConfigService {
  private readonly fallback = environment.apiUrl;
  private _apiUrl = this.fallback;

  get apiUrl(): string {
    return this._apiUrl;
  }

  async load(): Promise<void> {
    if (!environment.production) {
      return;
    }
    try {
      const res = await fetch(
        `https://api.github.com/repos/hibiINOVA/proyecto-ingrata/contents/url.txt?ref=main&t=${Date.now()}`,
        { cache: 'no-store', headers: { Accept: 'application/vnd.github+json' } }
      );
      if (res.ok) {
        const data = await res.json();
        const b64 = (data.content || '').replace(/\s/g, '');
        if (b64) {
          const url = atob(b64).trim();
          if (url) {
            this._apiUrl = url;
          }
        }
      }
    } catch {
      // mantener fallback
    }
  }
}
