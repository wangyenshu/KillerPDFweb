/* Prevents a deadlock in the .NET runtime (seen in .NET 10.0, src/mono/mono/mini/mini-generic-sharing.c).
 *
 * Three functions cache call wrappers under the "gshared" lock. While holding it, they compare signatures, which can take the loader lock. A
 * thread that already holds the loader lock and requests a wrapper takes the two locks in the opposite order. The replacements below always
 * take the loader lock first. The linker substitutes them for the originals (--wrap in KillerPDF.Web.csproj). */

typedef struct _MonoMethod MonoMethod;
typedef struct _MonoMethodSignature MonoMethodSignature;

void mono_loader_lock(void);
void mono_loader_unlock(void);

#define LOADER_FIRST(name)                                 \
    MonoMethod *__real_##name(MonoMethodSignature *sig);   \
    MonoMethod *__wrap_##name(MonoMethodSignature *sig)    \
    {                                                      \
        mono_loader_lock();                                \
        MonoMethod *wrapper = __real_##name(sig);          \
        mono_loader_unlock();                              \
        return wrapper;                                    \
    }

LOADER_FIRST(mini_get_gsharedvt_in_sig_wrapper)
LOADER_FIRST(mini_get_gsharedvt_out_sig_wrapper)
LOADER_FIRST(mini_get_interp_in_wrapper)
