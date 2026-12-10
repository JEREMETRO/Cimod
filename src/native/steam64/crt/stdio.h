#pragma once
typedef __SIZE_TYPE__ size_t;
#ifndef NULL
#define NULL 0
#endif
extern "C" int _snprintf(char *, size_t, const char *, ...);
