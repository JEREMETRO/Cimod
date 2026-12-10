#include "stdio.h"
extern "C" __declspec(dllimport) void *malloc(size_t);
extern "C" __declspec(dllimport) void free(void *);
extern "C" __declspec(dllimport) __declspec(noreturn) void abort(void);
void *operator new(size_t size) { void *p = malloc(size ? size : 1); if (!p) abort(); return p; }
void *operator new[](size_t size) { return operator new(size); }
void operator delete(void *p) noexcept { free(p); }
void operator delete[](void *p) noexcept { free(p); }
void operator delete(void *p, size_t) noexcept { free(p); }
void operator delete[](void *p, size_t) noexcept { free(p); }
extern "C" int _fltused = 0;
extern "C" int __stdcall DllMain(void *, unsigned long, void *) { return 1; }
