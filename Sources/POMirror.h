#import <Foundation/Foundation.h>
#import "POPhotoItem.h"

NS_ASSUME_NONNULL_BEGIN

/// "Сделать как в образце": one of the library's folders (the reference, sorted as it should be) is not touched, and
/// another (the target, a second copy of the archive on another drive) is made the same. A file is the same one on both
/// when it has the same name and size. On the target:
/// - a file the reference has at another place is moved to the reference's folder for it;
/// - a file of the reference the target lacks is copied there, into the same folder;
/// - a file the reference does not have that is a copy of one of the library's files — exact, or a lesser version of
///   the same picture (the reference got rid of it) — goes to the Trash, when what it is a copy of stays;
/// - any other file only the target has stays where it is.
/// The scan must have found the exact copies and the copy sets (POSimilarCopies) first. As on Windows.
@interface POMirror : NSObject

- (instancetype)initWithItems:(NSArray<POPhotoItem *> *)items reference:(NSURL *)reference target:(NSURL *)target NS_DESIGNATED_INITIALIZER;
- (instancetype)init NS_UNAVAILABLE;

@property (nonatomic, readonly) NSURL *reference;
@property (nonatomic, readonly) NSURL *target;
/// Files of the target to move within it, each to -folderForItem: (relative to the target).
@property (nonatomic, readonly, copy) NSArray<POPhotoItem *> *moves;
/// Files of the reference to copy into the target, each to -folderForItem: (relative to the target).
@property (nonatomic, readonly, copy) NSArray<POPhotoItem *> *copies;
/// Files of the target to take to the Trash.
@property (nonatomic, readonly, copy) NSArray<POPhotoItem *> *trash;
/// Files only the target has, which stay.
@property (nonatomic, readonly, copy) NSArray<POPhotoItem *> *kept;
/// Files already where the reference has them.
@property (nonatomic, readonly) NSUInteger inPlace;

/// The folder (relative to the target) an item of -moves or -copies goes into.
- (NSString *)folderForItem:(POPhotoItem *)item;

@end

NS_ASSUME_NONNULL_END
