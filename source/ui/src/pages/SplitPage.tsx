import MainPageContainer from "../components/MainPageContainer.tsx";
import PhonePage, {tabWidth, useActiveTab} from "./PhonePage.tsx";
import RadioPage from "./RadioPage.tsx";

// The default page, as the vacs client's split view (pages/SplitPage.tsx): the frequencies on the left, and the
// chosen tab's direct access keys on the right, as wide as the tab's grid.
function SplitPage() {
    const tab = useActiveTab();
    // The frame's borders (1px and 2px) on top of the keys
    const width = tab !== undefined ? `calc(${tabWidth(tab.columns, true)} + 3px)` : "40%";

    return (
        <div className="w-full h-full flex flex-row gap-1">
            <MainPageContainer>
                <RadioPage split />
            </MainPageContainer>
            <MainPageContainer width={width} className="max-w-[calc(100%-11.125rem)]">
                <PhonePage split />
            </MainPageContainer>
        </div>
    );
}

export default SplitPage;
