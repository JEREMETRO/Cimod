#pragma once
typedef __SIZE_TYPE__ size_t;
extern "C" void *memcpy(void *, const void *, size_t);
extern "C" void *memset(void *, int, size_t);
extern "C" char *strncpy(char *, const char *, size_t);
extern "C" size_t strlen(const char *);
extern "C" int strcmp(const char *, const char *);
