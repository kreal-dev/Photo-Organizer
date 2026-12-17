#import "POMirror.h"

static NSString *POMirrorKey(NSString *path) {
    return path.precomposedStringWithCanonicalMapping.lowercaseString;
}

static NSString *POMirrorNameSize(POPhotoItem *item) {
    return [NSString stringWithFormat:@"%@\x1f%llu", POMirrorKey(item.url.lastPathComponent), item.fileSize];
}

@implementation POMirror {
    NSMapTable<POPhotoItem *, NSString *> *_folders;
}

- (instancetype)initWithItems:(NSArray<POPhotoItem *> *)items reference:(NSURL *)reference target:(NSURL *)target {
    if ((self = [super init])) {
        _reference = reference;
        _target = target;
        _folders = [NSMapTable strongToStrongObjectsMapTable];
        NSString *referencePath = reference.URLByStandardizingPath.path, *targetPath = target.URLByStandardizingPath.path;
        NSMutableArray<POPhotoItem *> *mine = [NSMutableArray array], *theirs = [NSMutableArray array];
        for (POPhotoItem *item in items) {
            NSString *root = item.rootURL.URLByStandardizingPath.path;
            if ([root isEqualToString:referencePath]) [mine addObject:item];
            else if ([root isEqualToString:targetPath]) [theirs addObject:item];
        }

        // The target's files by their place, and by their name and size (several when the target has copies of one).
        NSMutableDictionary<NSString *, POPhotoItem *> *byPlace = [NSMutableDictionary dictionary];
        NSMutableDictionary<NSString *, NSMutableArray<POPhotoItem *> *> *byName = [NSMutableDictionary dictionary];
        for (POPhotoItem *item in theirs) {
            byPlace[POMirrorKey(item.relativePath)] = item;
            NSString *key = POMirrorNameSize(item);
            if (!byName[key]) byName[key] = [NSMutableArray array];
            [byName[key] addObject:item];
        }

        NSHashTable<POPhotoItem *> *claimed = [NSHashTable hashTableWithOptions:NSPointerFunctionsObjectPointerPersonality];
        NSHashTable<POPhotoItem *> *referenceItems = [NSHashTable hashTableWithOptions:NSPointerFunctionsObjectPointerPersonality];
        for (POPhotoItem *item in mine) [referenceItems addObject:item];
        NSMutableArray<POPhotoItem *> *moves = [NSMutableArray array], *copies = [NSMutableArray array];
        NSMutableArray<POPhotoItem *> *unplaced = [NSMutableArray array];
        // First every file already at its place, so that none of them is taken for another one moved.
        for (POPhotoItem *item in mine) {
            POPhotoItem *there = byPlace[POMirrorKey(item.relativePath)];
            if (there && there.fileSize == item.fileSize && ![claimed containsObject:there]) {
                [claimed addObject:there];
                _inPlace++;
            } else {
                [unplaced addObject:item];
            }
        }
        for (POPhotoItem *item in unplaced) {
            POPhotoItem *match = nil;
            for (POPhotoItem *candidate in byName[POMirrorNameSize(item)]) {
                if (![claimed containsObject:candidate]) { match = candidate; break; }
            }
            if (match) {
                [claimed addObject:match];
                [_folders setObject:item.currentFolder forKey:match];
                // Already in the folder the reference has it in (another letter case): nothing to do.
                if ([POMirrorKey(match.currentFolder) isEqualToString:POMirrorKey(item.currentFolder)]) _inPlace++;
                else [moves addObject:match];
            } else {
                [_folders setObject:item.currentFolder forKey:item];
                [copies addObject:item];
            }
        }

        // What is left of the target: copies of the library's files go, when what they are copies of stays (a file
        // of the reference, which the target will have, or a file of the target that does not go itself).
        NSMutableArray<POPhotoItem *> *left = [NSMutableArray array];
        for (POPhotoItem *item in theirs) if (![claimed containsObject:item]) [left addObject:item];
        NSHashTable<POPhotoItem *> *going = [NSHashTable hashTableWithOptions:NSPointerFunctionsObjectPointerPersonality];
        BOOL more = YES;
        while (more) {
            more = NO;
            for (POPhotoItem *item in left) {
                if ([going containsObject:item]) continue;
                NSMutableArray<POPhotoItem *> *keepers = [NSMutableArray array];
                if (item.duplicateOf) [keepers addObject:item.duplicateOf];
                if (item.betterCopy) [keepers addObject:item.betterCopy];
                // The original of exact copies, when one of them is the reference's: the reference's goes over.
                for (POPhotoItem *copy in item.duplicates ?: @[]) if ([referenceItems containsObject:copy]) [keepers addObject:copy];
                for (POPhotoItem *keeper in keepers) {
                    if (keeper == item || [going containsObject:keeper]) continue;
                    if ([referenceItems containsObject:keeper] || [claimed containsObject:keeper] || [theirs containsObject:keeper]) {
                        [going addObject:item];
                        more = YES;
                        break;
                    }
                }
            }
        }
        NSMutableArray<POPhotoItem *> *trash = [NSMutableArray array], *kept = [NSMutableArray array];
        for (POPhotoItem *item in left) [[going containsObject:item] ? trash : kept addObject:item];
        _moves = moves;
        _copies = copies;
        _trash = trash;
        _kept = kept;
    }
    return self;
}

- (NSString *)folderForItem:(POPhotoItem *)item {
    return [_folders objectForKey:item] ?: @"";
}

@end
