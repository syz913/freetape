#import "Capture.h"

#define FT_EXPORT __attribute__((visibility("default")))

NSError *FTError(NSString *message) {
    return [NSError errorWithDomain:@"FreeTape.Capture" code:1 userInfo:@{NSLocalizedDescriptionKey: message}];
}

NSString *FTErrorMessage(NSString *message, NSError *error) {
    return error ? [NSString stringWithFormat:@"%@：%@", message, error.localizedDescription] : message;
}

char *FTString(NSString *text) { return strdup(text.UTF8String ?: ""); }

static char *FTJson(NSArray *rows) {
    NSData *data = [NSJSONSerialization dataWithJSONObject:rows options:0 error:NULL];
    return FTString([[NSString alloc] initWithData:data encoding:NSUTF8StringEncoding] ?: @"[]");
}

FT_EXPORT void ft_string_free(char *text) { free(text); }

FT_EXPORT int ft_screen_permission(void) {
    return CGPreflightScreenCaptureAccess() || CGRequestScreenCaptureAccess();
}

// Display ID is the stable link to Avalonia. Bounds here are for capture pixels;
// the overlay obtains its own desktop position from Avalonia using the same ID.
FT_EXPORT char *ft_displays(void) {
    @autoreleasepool {
        NSMutableArray *rows = [NSMutableArray array];
        for (NSScreen *screen in NSScreen.screens) {
            NSNumber *number = screen.deviceDescription[@"NSScreenNumber"];
            if (!number) continue;
            CGDirectDisplayID identifier = number.unsignedIntValue;
            CGRect bounds = CGDisplayBounds(identifier);
            CGFloat scale = screen.backingScaleFactor;
            [rows addObject:@{ @"id": number, @"name": screen.localizedName,
                @"x": @(lround(bounds.origin.x)), @"y": @(lround(bounds.origin.y)),
                @"width": @(lround(NSWidth(screen.frame) * scale)), @"height": @(lround(NSHeight(screen.frame) * scale)),
                @"primary": @((BOOL)(CGDisplayIsMain(identifier) != 0)) }];
        }
        return FTJson(rows);
    }
}

FT_EXPORT char *ft_windows(char **errorMessage) {
    @autoreleasepool {
        dispatch_semaphore_t done = dispatch_semaphore_create(0);
        __block SCShareableContent *content = nil;
        __block NSError *failure = nil;
        [SCShareableContent getShareableContentExcludingDesktopWindows:YES onScreenWindowsOnly:YES
            completionHandler:^(SCShareableContent *result, NSError *error) {
                content = result;
                failure = error;
                dispatch_semaphore_signal(done);
            }];
        if (dispatch_semaphore_wait(done, dispatch_time(DISPATCH_TIME_NOW, 8 * NSEC_PER_SEC)) != 0) {
            *errorMessage = FTString(@"读取 macOS 窗口超时。");
            return NULL;
        }
        if (!content) {
            *errorMessage = FTString(FTErrorMessage(@"无法读取 macOS 窗口，请检查屏幕录制权限", failure));
            return NULL;
        }
        NSMutableArray *rows = [NSMutableArray array];
        for (SCWindow *window in content.windows) {
            SCRunningApplication *app = window.owningApplication;
            if (!app || app.processID == getpid() || window.windowLayer != 0 ||
                window.frame.size.width < 16 || window.frame.size.height < 16) continue;
            NSString *name = app.applicationName.length ? app.applicationName : app.bundleIdentifier;
            if (!name.length) continue;
            [rows addObject:@{ @"id": @(window.windowID), @"pid": @(app.processID),
                @"application": app.bundleIdentifier.length ? app.bundleIdentifier : name,
                @"title": window.title.length ? [NSString stringWithFormat:@"%@ · %@", name, window.title] : name }];
        }
        return FTJson(rows);
    }
}

FT_EXPORT char *ft_applications(void) {
    @autoreleasepool {
        NSMutableArray *rows = [NSMutableArray array];
        for (NSRunningApplication *app in NSWorkspace.sharedWorkspace.runningApplications) {
            if (app.processIdentifier <= 0 || app.processIdentifier == getpid() || app.terminated ||
                !app.bundleIdentifier.length || !app.localizedName.length ||
                app.activationPolicy == NSApplicationActivationPolicyProhibited) continue;
            [rows addObject:@{ @"pid": @(app.processIdentifier), @"identifier": app.bundleIdentifier, @"name": app.localizedName }];
        }
        return FTJson(rows);
    }
}

NSArray<AVCaptureDevice *> *FTMicrophones(void) {
    // Enumerate the audio media type rather than filtering by a specific device type;
    // this includes USB, Bluetooth, and virtual inputs as well as the built-in mic.
#pragma clang diagnostic push
#pragma clang diagnostic ignored "-Wdeprecated-declarations"
    return [AVCaptureDevice devicesWithMediaType:AVMediaTypeAudio];
#pragma clang diagnostic pop
}

FT_EXPORT char *ft_microphones(void) {
    @autoreleasepool {
        NSMutableArray *rows = [NSMutableArray array];
        for (AVCaptureDevice *device in FTMicrophones())
            [rows addObject:@{ @"id": device.uniqueID, @"name": device.localizedName }];
        return FTJson(rows);
    }
}

SCDisplay *FTDisplay(SCShareableContent *content, CGDirectDisplayID identifier) {
    for (SCDisplay *display in content.displays) if (display.displayID == identifier) return display;
    return nil;
}

NSArray<SCRunningApplication *> *FTOwnApplication(SCShareableContent *content) {
    for (SCRunningApplication *app in content.applications)
        if (app.processID == getpid()) return @[app];
    return @[];
}
