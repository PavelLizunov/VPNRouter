// Avalonia.Android 12.2.2 imports these two API 24 symbols from "android".
// The resolver loads this library only on API 23. Keep libandroid in DT_NEEDED
// so its ordinary window functions remain visible through this handle.
typedef void *(*get_clock_fn)(void);
typedef void (*frame_fn)(int, void *);
typedef void (*post_frame_fn)(void *, frame_fn, void *);

static get_clock_fn get_clock;
static post_frame_fn post_frame;

void vpnrouter_init_frame_clock(get_clock_fn get, post_frame_fn post)
{
    get_clock = get;
    post_frame = post;
}

void *AChoreographer_getInstance(void)
{
    return get_clock();
}

void AChoreographer_postFrameCallback(void *clock, frame_fn frame, void *data)
{
    post_frame(clock, frame, data);
}
