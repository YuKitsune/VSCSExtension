import {useCallback, useState} from "react";
import AudioDevices from "./AudioDevices.tsx";
import VolumeSettings from "./VolumeSettings.tsx";

// The Audio tab: vatSys's volumes, then its audio devices
function AudioSettings() {
    const [volumeError, setVolumeError] = useState<string | undefined>();
    const onVolumeError = useCallback((error: string | undefined) => setVolumeError(error), []);

    return (
        <div className="h-full w-full flex flex-col">
            <div className="w-full grow min-h-0 flex flex-row">
                <VolumeSettings onError={onVolumeError} />
                <AudioDevices />
            </div>
            {volumeError !== undefined && (
                <p className="px-3 py-1 border-t-2 border-zinc-200 text-red-700 font-semibold truncate">
                    {volumeError}
                </p>
            )}
        </div>
    );
}

export default AudioSettings;
