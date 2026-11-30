// Used only by the disposable macOS rendered benchmark process.
#import <AppKit/AppKit.h>
#import <objc/runtime.h>

static void ignore_activate(id app, SEL method) {}
static void ignore_activate_with_flag(id app, SEL method, BOOL ignoreOtherApps) {}
static BOOL ignore_running_activate(id application, SEL method, NSApplicationActivationOptions options) { return NO; }

__attribute__((constructor)) static void configure_benchmark_window(void)
{
    Class application = [NSApplication class];
    Method legacy = class_getInstanceMethod(application, @selector(activateIgnoringOtherApps:));
    if (legacy) method_setImplementation(legacy, (IMP)ignore_activate_with_flag);
    Method current = class_getInstanceMethod(application, @selector(activate));
    if (current) method_setImplementation(current, (IMP)ignore_activate);
    Method running = class_getInstanceMethod([NSRunningApplication class], @selector(activateWithOptions:));
    if (running) method_setImplementation(running, (IMP)ignore_running_activate);
    fputs("STORYGRAPH BENCHMARK FOCUS SUPPRESSION ENABLED\n", stderr);
}
